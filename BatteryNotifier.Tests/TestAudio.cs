namespace BatteryNotifier.Tests;

internal static class TestAudio
{
    internal static byte[] Wav(short[] samples, int channels, bool extensible)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write((extensible ? 60 : 36) + samples.Length * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(extensible ? 40 : 16);
        writer.Write(extensible ? unchecked((short)0xFFFE) : (short)1);
        writer.Write((short)channels);
        writer.Write(48000);
        writer.Write(96000 * channels);
        writer.Write((short)(2 * channels));
        writer.Write((short)16);
        if (extensible)
        {
            writer.Write((short)22);
            writer.Write((short)16);
            writer.Write(0);
            writer.Write((short)1);
            writer.Write(new byte[14]);
        }
        writer.Write("data"u8);
        writer.Write(samples.Length * 2);
        foreach (var sample in samples)
            writer.Write(sample);
        return stream.ToArray();
    }
}
