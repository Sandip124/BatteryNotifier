using BatteryNotifier.Core.Utils;

namespace BatteryNotifier.Tests;

public class AudioDecodeTests
{
    private const short Pcm = 1;
    private const short Float = 3;

    [Theory]
    [InlineData(Pcm, 2)]
    [InlineData(Float, 0)]
    public void ReadWavMono_ExtensibleHeader_ReadsOnlyPcm(short subFormat, int expectedSamples)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, ExtensibleWav(subFormat, 16384, -16384));

            var samples = AudioDecode.ReadWavMono(path, out var sampleRate).ToList();

            Assert.Equal(48000, sampleRate);
            Assert.Equal(expectedSamples, samples.Count);
            Assert.All(samples, sample => Assert.Equal(0.5f, Math.Abs(sample)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] ExtensibleWav(short subFormat, params short[] samples)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(60 + samples.Length * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(40);
        writer.Write(unchecked((short)0xFFFE));
        writer.Write((short)1);
        writer.Write(48000);
        writer.Write(96000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write((short)22);
        writer.Write((short)16);
        writer.Write(4);
        writer.Write(subFormat);
        writer.Write(new byte[14]);
        writer.Write("data"u8);
        writer.Write(samples.Length * 2);
        foreach (var sample in samples)
            writer.Write(sample);
        return stream.ToArray();
    }
}
