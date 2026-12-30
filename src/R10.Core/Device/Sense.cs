using System.Buffers.Binary;

namespace R10.Core.Device;

/// <summary>The scanner's own explanation of why a command did not end normally.</summary>
/// <param name="IsShort">Fewer bytes than asked for were available.</param>
/// <param name="Missing">How many of the requested bytes were missing.</param>
internal readonly record struct Sense(byte Key, byte Asc, byte Ascq, bool IsShort, int Missing)
{
    public const int Length = 14;

    public static Sense Parse(ReadOnlySpan<byte> b) =>
        new((byte)(b[2] & 0x0f), b[12], b[13], (b[2] & 0x20) != 0, BinaryPrimitives.ReadInt32BigEndian(b[3..]));

    /// <summary>null when it describes something harmless.</summary>
    public ScanException? Error => (Key, Asc, Ascq) switch
    {
        (0 or 6, _, _) => null, // fine, or "I was just switched on"
        (_, 0x3a, _) => new(ScanProblem.NoPaper),
        (3, 0x80, 0x01) => new(ScanProblem.CoverOpen),
        (3, 0x80, _) => new(ScanProblem.PaperJam),
        _ => AsDeviceError(),
    };

    public ScanException AsDeviceError() => new(ScanProblem.Device, $"{Key:X2}/{Asc:X2}/{Ascq:X2}");
}
