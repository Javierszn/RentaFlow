using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed record ProfileView(Guid UserId, string FullName, string Email, UserRole Role, bool HasAvatar)
{
    public static ProfileView From(User user) => new(user.Id, user.FullName, user.Email, user.Role, user.AvatarFileKey is not null);
}

public sealed class ProfileService(IAppData data, ICurrentUserService current, IPasswordHasher passwords,
    IFileStorageService files, IBusinessClock clock)
{
    public const int MaxAvatarBytes = 2 * 1024 * 1024;

    public async Task<Result<ProfileView>> GetAsync(CancellationToken ct)
    {
        var user = await FindAsync(false, ct);
        return user is not null ? ProfileView.From(user) : Error.Unauthorized;
    }

    public async Task<Result<ProfileView>> RenameAsync(ProfileRequest input, CancellationToken ct)
    {
        var user = await FindAsync(true, ct);
        if (user is null)
            return Error.Unauthorized;
        user.Rename(input.FullName);
        return await data.TrySaveAsync(ct) ? ProfileView.From(user) : Error.ConcurrentWrite;
    }

    public async Task<Result<bool>> ChangePasswordAsync(ChangePasswordRequest input, CancellationToken ct)
    {
        var user = await FindAsync(true, ct);
        if (user is null)
            return Error.Unauthorized;
        if (!passwords.Verify(input.CurrentPassword, user.PasswordHash))
            return Error.Invalid("profile.password", "La contraseña actual es incorrecta.");

        var now = clock.UtcNow;
        var tokens = await data.ListAsync(data.Query<RefreshToken>(true)
            .Where(x => x.UserId == user.Id && x.RevokedAt == null), ct);
        user.ChangePassword(passwords.Hash(input.NewPassword));
        foreach (var token in tokens)
            token.Revoke(now);

        return await data.TrySaveAsync(ct) ? true : Error.ConcurrentWrite;
    }

    public async Task<Result<ProfileView>> UploadAvatarAsync(string name, long length, Stream source, CancellationToken ct)
    {
        var user = await FindAsync(true, ct);
        if (user is null)
            return Error.Unauthorized;
        using var upload = await UploadContent.ReadAsync(name, length, MaxAvatarBytes, allowPdf: false, source, ct);
        if (upload is null)
            return Error.Invalid("profile.avatar_format", "Envía una imagen JPG o PNG válida de hasta 2 MB.");

        var previous = user.AvatarFileKey;
        var key = await files.SaveAsync(user.OrganizationId, upload.Content, upload.Format, ct);
        user.SetAvatar(key);
        if (!await data.TrySaveAsync(ct))
        {
            await files.DeleteAsync(user.OrganizationId, key, CancellationToken.None);
            return Error.ConcurrentWrite;
        }
        if (previous is not null)
            await files.DeleteAsync(user.OrganizationId, previous, CancellationToken.None);
        return ProfileView.From(user);
    }

    public async Task<Result<DocumentDownload>> GetAvatarAsync(CancellationToken ct)
    {
        var user = await FindAsync(false, ct);
        if (user?.AvatarFileKey is not { } key)
            return Error.NotFound("la foto de perfil");
        var file = await files.OpenAsync(user.OrganizationId, key, ct);
        return file is not null ? new DocumentDownload(file.Content, file.ContentType, "avatar" + file.Extension)
            : Error.NotFound("la foto de perfil");
    }

    public async Task<Result<ProfileView>> RemoveAvatarAsync(CancellationToken ct)
    {
        var user = await FindAsync(true, ct);
        if (user is null)
            return Error.Unauthorized;
        if (user.AvatarFileKey is not { } key)
            return ProfileView.From(user);
        user.SetAvatar(null);
        if (!await data.TrySaveAsync(ct))
            return Error.ConcurrentWrite;
        await files.DeleteAsync(user.OrganizationId, key, CancellationToken.None);
        return ProfileView.From(user);
    }

    private Task<User?> FindAsync(bool tracked, CancellationToken ct) =>
        data.FirstAsync(data.Query<User>(tracked).Where(x => x.Id == current.UserId && x.IsActive), ct);
}

