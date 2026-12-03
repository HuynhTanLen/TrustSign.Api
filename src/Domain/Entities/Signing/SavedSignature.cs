namespace TrustSign.Domain.Entities.Signing;

/// <summary>Cách tạo chữ ký mẫu: vẽ tay, gõ tên chọn font, hoặc tải ảnh lên (F27).</summary>
public enum SavedSignatureKind
{
    Draw = 0,
    Type = 1,
    Upload = 2,
}

/// <summary>Chữ ký mẫu của một người dùng (F27): ảnh PNG nền trong suốt, dùng lại khi ký hợp đồng.</summary>
public sealed class SavedSignature
{
    public const int MaxLabelLength = 60;

    /// <summary>Giới hạn số chữ ký mẫu mỗi người, để ảnh lưu trong database không phình vô hạn.</summary>
    public const int MaxPerUser = 10;

    private SavedSignature()
    {
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string Label { get; private set; } = null!;

    public SavedSignatureKind Kind { get; private set; }

    /// <summary>Ảnh PNG, tối đa 512 KB (cùng giới hạn với ảnh chữ ký khi ký).</summary>
    public byte[] Png { get; private set; } = null!;

    public bool IsDefault { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static SavedSignature Create(Guid userId, string label, SavedSignatureKind kind, byte[] png, bool isDefault, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        UserId = userId,
        Label = label.Trim(),
        Kind = kind,
        Png = png,
        IsDefault = isDefault,
        CreatedAt = now,
    };

    public void SetDefault(bool isDefault) => IsDefault = isDefault;
}
