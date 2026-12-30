namespace R10.Core.Device;

/// <summary>Passes everything on and writes it to a file, so a scan can be played back without paper.</summary>
public sealed class RecordingTransport(ITransport inner, string path) : ITransport
{
    private readonly BinaryWriter log = new(File.Create(path));

    public (uint Status, byte[] Reply) Exchange(ReadOnlySpan<byte> command, ReadOnlySpan<byte> payload, int replyLength, TimeSpan timeout)
    {
        var r = inner.Exchange(command, payload, replyLength, timeout);
        log.Write((byte)command.Length);
        log.Write(command);
        log.Write(payload.Length);
        log.Write(payload);
        log.Write(r.Status);
        log.Write(r.Reply.Length);
        log.Write(r.Reply);
        log.Flush(); // whatever goes wrong next, this much is safe
        return r;
    }

    public void Dispose() { log.Dispose(); inner.Dispose(); }
}

/// <summary>Answers from a recording. Insists on the same commands in the same order.</summary>
public sealed class ReplayTransport(string path) : ITransport
{
    private readonly BinaryReader log = new(File.OpenRead(path));

    public (uint Status, byte[] Reply) Exchange(ReadOnlySpan<byte> command, ReadOnlySpan<byte> payload, int replyLength, TimeSpan timeout)
    {
        if (log.BaseStream.Position == log.BaseStream.Length) throw new ScanException(ScanProblem.BadReply, "the recording has ended");
        var c = log.ReadBytes(log.ReadByte());
        var p = log.ReadBytes(log.ReadInt32());
        var status = log.ReadUInt32();
        var reply = log.ReadBytes(log.ReadInt32());
        if (!command.SequenceEqual(c) || !payload.SequenceEqual(p) || reply.Length != replyLength)
            throw new ScanException(ScanProblem.BadReply, $"the recording has {Convert.ToHexString(c)}, asked was {Convert.ToHexString(command)}");
        return (status, reply);
    }

    public void Dispose() => log.Dispose();
}
