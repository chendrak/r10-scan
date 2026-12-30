namespace R10.Core.Device;

/// <summary>Carries one command to the scanner and its answer back.</summary>
public interface ITransport : IDisposable
{
    /// <returns>The scanner's status (0 = fine) and <paramref name="replyLength"/> bytes.</returns>
    (uint Status, byte[] Reply) Exchange(ReadOnlySpan<byte> command, ReadOnlySpan<byte> payload, int replyLength, TimeSpan timeout);
}
