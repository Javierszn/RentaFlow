using RentaFlow.Domain;

namespace RentaFlow.Application;

public enum ErrorKind { Invalid, Unauthorized, Forbidden, NotFound, Conflict }

public sealed record Error(string Code, string Message, ErrorKind Kind)
{
    public static Error NotFound(string entity) => new("resource.not_found", $"No se encontró {entity}.", ErrorKind.NotFound);
    public static Error Invalid(string code, string message) => new(code, message, ErrorKind.Invalid);
    public static Error Unauthorized => new("auth.invalid", "Las credenciales o la sesión son inválidas.", ErrorKind.Unauthorized);
    public static Error Conflict(string code, string message) => new(code, message, ErrorKind.Conflict);
    public static Error Conflict(DomainError error) => Conflict(error.Code, error.Message);
    public static Error ConcurrentWrite => Conflict("data.concurrent_write", "Los datos cambiaron. Consulta el recurso e inténtalo de nuevo.");
}

public sealed class Result<T>
{
    private readonly T? value;
    private Result(T value) => this.value = value;
    private Result(Error error) => Error = error;
    public Error? Error { get; }
    public bool Succeeded => Error is null;
    public T Value => Succeeded ? value! : throw new InvalidOperationException("El resultado contiene un error.");
    public static implicit operator Result<T>(T value) => new(value);
    public static implicit operator Result<T>(Error error) => new(error);
}

public interface ICurrentUserService
{
    Guid? UserId { get; }
    Guid? OrganizationId { get; }
    UserRole? Role { get; }
}

public interface IBusinessClock
{
    DateTimeOffset UtcNow { get; }
    DateOnly Today { get; }
}

public enum FileFormat { Pdf, Jpeg, Png, Xml }
public sealed record StoredFile(Stream Content, string ContentType, string Extension);

public interface IFileStorageService
{
    Task<string> SaveAsync(Guid organizationId, Stream content, FileFormat format, CancellationToken ct);
    Task<StoredFile?> OpenAsync(Guid organizationId, string key, CancellationToken ct);
    Task DeleteAsync(Guid organizationId, string key, CancellationToken ct);
}

public sealed record BillingDocument(Organization Organization, LeaseTenant Tenant, RentCharge Charge,
    DateTimeOffset IssuedAt, IReadOnlyList<ChargePayment> Payments);
public sealed record PacStamp(Guid Uuid, string Series, string Folio, byte[] Xml);

public interface IPacBillingService
{
    Task<PacStamp> StampAsync(BillingDocument document, CancellationToken ct);
}

public interface IReceiptPdfService
{
    byte[] Generate(BillingDocument document, PacStamp? stamp = null);
}

public interface INotificationService
{
    string CreateWhatsAppReminder(LeaseTenant tenant, string unitCode, RentCharge charge);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public interface IAuthService
{
    Task<Result<TokenResponse>> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<Result<TokenResponse>> RefreshAsync(RefreshRequest request, CancellationToken ct);
    Task<Result<bool>> LogoutAsync(string refreshToken, CancellationToken ct);
}

public interface IAppData
{
    IQueryable<TEntity> Query<TEntity>(bool tracked = false) where TEntity : Entity;
    Task<List<T>> ListAsync<T>(IQueryable<T> query, CancellationToken ct);
    Task<T?> FirstAsync<T>(IQueryable<T> query, CancellationToken ct);
    Task<bool> AnyAsync<T>(IQueryable<T> query, CancellationToken ct);
    void Add(Entity entity);
    void Remove(Entity entity);
    Task<bool> TrySaveAsync(CancellationToken ct);
    Task<bool> TrySaveInTransactionAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken ct);
    void ResetTracking();
}

