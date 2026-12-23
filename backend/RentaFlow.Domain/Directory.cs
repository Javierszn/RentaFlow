namespace RentaFlow.Domain;

public sealed class Organization : Entity
{
    public const int MaxContactWhatsAppLength = 16;
    private Organization() { }

    public Organization(Guid id, string name, string taxId, DateTimeOffset createdAt, bool trackExpenses = false)
    {
        Id = id;
        Name = name;
        TaxId = taxId;
        CreatedAt = createdAt;
        TrackExpenses = trackExpenses;
    }

    public string Name { get; private set; } = "";
    public string TaxId { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    public bool TrackExpenses { get; private set; }
    public string? ContactWhatsApp { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public void UpdateSettings(string name, string taxId, bool trackExpenses, string? contactWhatsApp)
    {
        (Name, TaxId, TrackExpenses) = (name.Trim(), taxId.Trim().ToUpperInvariant(), trackExpenses);
        var digits = contactWhatsApp?.Trim().TrimStart('+');
        ContactWhatsApp = string.IsNullOrEmpty(digits) ? null : digits.Length == 10 ? "52" + digits : digits;
    }
}

public sealed class User : TenantEntity
{
    private User() { }

    public User(Guid organizationId, string email, string passwordHash, string fullName, UserRole role,
        DateTimeOffset now) : base(organizationId)
    {
        Email = NormalizeEmail(email);
        PasswordHash = passwordHash;
        FullName = fullName.Trim();
        Role = role;
        CreatedAt = now;
    }

    public string Email { get; private set; } = "";
    public string PasswordHash { get; private set; } = "";
    public string FullName { get; private set; } = "";
    public string? AvatarFileKey { get; private set; }
    public Guid SecurityStamp { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public UserRole Role { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public void Rename(string name) => FullName = name.Trim();
    public void SetAvatar(string? fileKey) => AvatarFileKey = fileKey;
    public void ChangePassword(string hash) => (PasswordHash, SecurityStamp) = (hash, Guid.NewGuid());
}

public sealed class RefreshToken : TenantEntity
{
    private RefreshToken() { }

    public RefreshToken(Guid organizationId, Guid userId, Guid familyId, string tokenHash,
        DateTimeOffset expiresAt, Guid securityStamp = default) : base(organizationId)
    {
        UserId = userId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
        SecurityStamp = securityStamp;
    }

    public Guid UserId { get; private set; }
    public Guid FamilyId { get; private set; }
    public string TokenHash { get; private set; } = "";
    public DateTimeOffset ExpiresAt { get; private set; }
    public Guid SecurityStamp { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? ReplacedById { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public bool IsUsable(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public void Revoke(DateTimeOffset now, Guid? replacementId = null)
    {
        RevokedAt ??= now;
        ReplacedById ??= replacementId;
    }
}

public sealed class Property : TenantEntity
{
    private Property() { }

    public Property(Guid organizationId, string name, string address, string city, int totalFloors)
        : base(organizationId) => Update(name, address, city, totalFloors, true);

    public string Name { get; private set; } = "";
    public string Address { get; private set; } = "";
    public string City { get; private set; } = "";
    public int TotalFloors { get; private set; }
    public bool IsActive { get; private set; }

    public void Update(string name, string address, string city, int totalFloors, bool active) =>
        (Name, Address, City, TotalFloors, IsActive) =
        (name.Trim(), address.Trim(), city.Trim(), totalFloors, active);
}

public sealed class Unit : TenantEntity
{
    private Unit() { }

    public Unit(Guid organizationId, Guid propertyId, string code, int floor, decimal areaSqm,
        decimal baseMonthlyRent, decimal defaultMaintenanceFee, bool maintenance = false) : base(organizationId)
    {
        PropertyId = propertyId;
        Update(code, floor, areaSqm, baseMonthlyRent, defaultMaintenanceFee, maintenance);
    }

    public Guid PropertyId { get; private set; }
    public string Code { get; private set; } = "";
    public int Floor { get; private set; }
    public decimal AreaSqm { get; private set; }
    public decimal BaseMonthlyRent { get; private set; }
    public decimal DefaultMaintenanceFee { get; private set; }
    public UnitStatus Status { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public DomainError? Update(string code, int floor, decimal areaSqm, decimal baseMonthlyRent,
        decimal defaultMaintenanceFee, bool maintenance)
    {
        if (maintenance && Status == UnitStatus.Occupied)
            return new("unit.occupied", "Una unidad ocupada no puede pasar a mantenimiento.");
        (Code, Floor, AreaSqm, BaseMonthlyRent, DefaultMaintenanceFee) =
            (code.Trim().ToUpperInvariant(), floor, areaSqm, baseMonthlyRent, defaultMaintenanceFee);
        if (Status != UnitStatus.Occupied)
            Status = maintenance ? UnitStatus.Maintenance : UnitStatus.Available;
        return null;
    }

    public DomainError? Occupy()
    {
        if (Status == UnitStatus.Maintenance)
            return new("unit.maintenance", "La unidad está en mantenimiento.");
        Status = UnitStatus.Occupied;
        return null;
    }

    public void Release()
    {
        if (Status == UnitStatus.Occupied)
            Status = UnitStatus.Available;
    }
}

public sealed class LeaseTenant : TenantEntity
{
    private LeaseTenant() { }

    public LeaseTenant(Guid organizationId, Guid? userId, string businessName, string rfc,
        string taxRegime, string cfdiUse, string contactName, string email, string whatsAppPhone)
        : base(organizationId) =>
        Update(userId, businessName, rfc, taxRegime, cfdiUse, contactName, email, whatsAppPhone);

    public Guid? UserId { get; private set; }
    public string BusinessName { get; private set; } = "";
    public string Rfc { get; private set; } = "";
    public string TaxRegime { get; private set; } = "";
    public string CfdiUse { get; private set; } = "";
    public string ContactName { get; private set; } = "";
    public string Email { get; private set; } = "";
    public string WhatsAppPhone { get; private set; } = "";

    public void Update(Guid? userId, string businessName, string rfc, string taxRegime,
        string cfdiUse, string contactName, string email, string whatsAppPhone) =>
        (UserId, BusinessName, Rfc, TaxRegime, CfdiUse, ContactName, Email, WhatsAppPhone) =
        (userId, businessName.Trim(), rfc.Trim().ToUpperInvariant(), taxRegime, cfdiUse.ToUpperInvariant(),
            contactName.Trim(), User.NormalizeEmail(email), whatsAppPhone.Trim());
}

