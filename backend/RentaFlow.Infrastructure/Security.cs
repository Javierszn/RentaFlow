using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RentaFlow.Application;
using RentaFlow.Domain;
using RentaFlow.Infrastructure.Persistence;

namespace RentaFlow.Infrastructure;

public sealed class JwtSettings
{
    public string Issuer { get; init; } = "RentaFlow";
    public string Audience { get; init; } = "RentaFlow.Api";
    public string SigningKey { get; init; } = "";
    public int AccessMinutes { get; init; } = 20;
    public int RefreshDays { get; init; } = 14;

    public bool HasValidKey()
    {
        try { return Convert.FromBase64String(SigningKey).Length >= 32; }
        catch (FormatException) { return false; }
    }

    public SymmetricSecurityKey CreateKey() => new(Convert.FromBase64String(SigningKey));
}

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUserService
{
    public const string OrganizationClaim = "org";
    public const string RoleClaim = "role";
    public const string SecurityStampClaim = "sst";

    private ClaimsPrincipal? Principal => accessor.HttpContext?.User.Identity?.IsAuthenticated == true
        ? accessor.HttpContext.User : null;
    public Guid? UserId => Id(Principal, JwtRegisteredClaimNames.Sub);
    public Guid? OrganizationId => Id(Principal, OrganizationClaim);
    public UserRole? Role => ReadRole(Principal);

    internal static Guid? Id(ClaimsPrincipal? principal, string name) =>
        Guid.TryParse(principal?.FindFirstValue(name), out var id) && id != Guid.Empty ? id : null;

    internal static UserRole? ReadRole(ClaimsPrincipal? principal) =>
        Enum.TryParse<UserRole>(principal?.FindFirstValue(RoleClaim), out var role) && Enum.IsDefined(role) ? role : null;
}

public sealed class JwtSessionValidator(RentaFlowDbContext db, TenantScope scope)
{
    public async Task<bool> IsActiveAsync(ClaimsPrincipal? principal, CancellationToken ct)
    {
        if (HttpCurrentUser.Id(principal, JwtRegisteredClaimNames.Sub) is not { } userId ||
            HttpCurrentUser.Id(principal, HttpCurrentUser.OrganizationClaim) is not { } organizationId ||
            HttpCurrentUser.ReadRole(principal) is not { } role)
            return false;
        scope.UseOrganization(organizationId);
        var stamp = HttpCurrentUser.Id(principal, HttpCurrentUser.SecurityStampClaim) ?? Guid.Empty;
        return await db.AnyAsync(db.Query<Organization>().Where(x => x.IsActive), ct) &&
            await db.AnyAsync(db.Query<User>().Where(x => x.Id == userId && x.IsActive && x.Role == role &&
                x.SecurityStamp == stamp), ct);
    }
}

public sealed class BcryptPasswordHasher : IPasswordHasher
{
    public string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);
    public bool Verify(string password, string hash) => BCrypt.Net.BCrypt.Verify(password, hash);
}

public sealed class AuthService(IServiceScopeFactory scopes, ICurrentUserService current, IPasswordHasher passwords,
    IOptions<JwtSettings> options, TimeProvider timeProvider) : IAuthService
{
    private static readonly Lazy<string> DummyHash = new(() =>
        BCrypt.Net.BCrypt.HashPassword(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), workFactor: 12));

    public async Task<Result<TokenResponse>> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = SetOrganization(scope.ServiceProvider, request.OrganizationId);
        var email = User.NormalizeEmail(request.Email);
        var user = await db.FirstAsync(db.Query<User>().Where(x => x.Email == email && x.IsActive), ct);
        var verified = passwords.Verify(request.Password, user?.PasswordHash ?? DummyHash.Value);
        if (user is null || !verified || !await OrganizationIsActiveAsync(db, ct))
            return Error.Unauthorized;

        var now = timeProvider.GetUtcNow();
        var (token, secret) = CreateRefresh(user, Guid.NewGuid(), now.AddDays(options.Value.RefreshDays));
        db.Add(token);
        if (!await db.TrySaveAsync(ct))
            return Error.ConcurrentWrite;
        return CreateResponse(user, token, secret, now);
    }

    public async Task<Result<TokenResponse>> RefreshAsync(RefreshRequest request, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = SetOrganization(scope.ServiceProvider, request.OrganizationId);
        var hash = Hash(request.RefreshToken);
        var previous = await db.FirstAsync(db.Query<RefreshToken>(true).Where(x => x.TokenHash == hash), ct);
        var now = timeProvider.GetUtcNow();
        if (previous is null || previous.ExpiresAt <= now)
            return Error.Unauthorized;
        if (previous.ReplacedById is not null)
        {
            await RevokeFamilyAsync(db, previous.UserId, previous.FamilyId, now, ct);
            return Error.Unauthorized;
        }

        var user = await db.FirstAsync(db.Query<User>().Where(x => x.Id == previous.UserId && x.IsActive), ct);
        if (!previous.IsUsable(now) || user is null || previous.SecurityStamp != user.SecurityStamp ||
            !await OrganizationIsActiveAsync(db, ct))
            return Error.Unauthorized;

        var (token, secret) = CreateRefresh(user, previous.FamilyId, previous.ExpiresAt);
        previous.Revoke(now, token.Id);
        db.Add(token);
        if (!await db.TrySaveAsync(ct))
            return Error.Unauthorized;
        return CreateResponse(user, token, secret, now);
    }

    public async Task<Result<bool>> LogoutAsync(string refreshToken, CancellationToken ct)
    {
        if (current.OrganizationId is not { } organization || current.UserId is not { } userId)
            return Error.Unauthorized;

        await using var scope = scopes.CreateAsyncScope();
        var db = SetOrganization(scope.ServiceProvider, organization);
        var hash = Hash(refreshToken);
        var token = await db.FirstAsync(db.Query<RefreshToken>().Where(x => x.UserId == userId && x.TokenHash == hash), ct);
        if (token is null)
            return true;
        return await RevokeFamilyAsync(db, userId, token.FamilyId, timeProvider.GetUtcNow(), ct)
            ? true : Error.ConcurrentWrite;
    }

    private static async Task<bool> RevokeFamilyAsync(RentaFlowDbContext db, Guid userId, Guid familyId,
        DateTimeOffset now, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var active = await db.ListAsync(db.Query<RefreshToken>(true)
                .Where(x => x.UserId == userId && x.FamilyId == familyId && x.RevokedAt == null), ct);
            foreach (var token in active)
                token.Revoke(now);

            if (await db.TrySaveAsync(ct))
                return true;
            db.ResetTracking();
        }
        return false;
    }

    private static RentaFlowDbContext SetOrganization(IServiceProvider services, Guid organization)
    {
        services.GetRequiredService<TenantScope>().UseOrganization(organization);
        return services.GetRequiredService<RentaFlowDbContext>();
    }

    private static Task<bool> OrganizationIsActiveAsync(RentaFlowDbContext db, CancellationToken ct) =>
        db.AnyAsync(db.Query<Organization>().Where(x => x.IsActive), ct);

    private static (RefreshToken token, string secret) CreateRefresh(User user, Guid familyId,
        DateTimeOffset expires)
    {
        var secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (new RefreshToken(user.OrganizationId, user.Id, familyId, Hash(secret), expires, user.SecurityStamp), secret);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(token)));

    private TokenResponse CreateResponse(User user, RefreshToken refresh, string secret, DateTimeOffset now)
    {
        var jwt = options.Value;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = now.AddMinutes(jwt.AccessMinutes).UtcDateTime,
            SigningCredentials = new SigningCredentials(jwt.CreateKey(), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
                [HttpCurrentUser.OrganizationClaim] = user.OrganizationId.ToString(),
                [HttpCurrentUser.RoleClaim] = user.Role.ToString(),
                [HttpCurrentUser.SecurityStampClaim] = user.SecurityStamp.ToString()
            }
        });
        return new TokenResponse(token, jwt.AccessMinutes * 60, secret, refresh.ExpiresAt);
    }
}

