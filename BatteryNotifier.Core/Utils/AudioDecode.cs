using NLayer;

namespace BatteryNotifier.Core.Utils;

public static class AudioDecode
{
    private const short ExtensibleFormat = unchecked((short)0xFFFE);

    public static IEnumerable<float> ReadWavMono(string path, out int sampleRate)
    {
        sampleRate = 0;
        using var fs = File.OpenRead(path);
        using var reader = new BinaryReader(fs);

        if (new string(reader.ReadChars(4)) != "RIFF") return [];
        reader.ReadInt32();
        if (new string(reader.ReadChars(4)) != "WAVE") return [];

        var format = default(WavFormat);
        byte[]? data = null;

        while (fs.Position + 8 <= fs.Length)
        {
            var chunkId = new string(reader.ReadChars(4));
            int chunkSize = reader.ReadInt32();
            if (chunkSize < 0 || fs.Position + chunkSize > fs.Length + 1) break;

            if (chunkId == "fmt ")
            {
                format = ReadFormat(reader, chunkSize);
                sampleRate = format.SampleRate;
            }
            else if (chunkId == "data")
            {
                data = reader.ReadBytes(chunkSize);
            }
            else
            {
                reader.ReadBytes(chunkSize);
            }

            // WAV: chunks are padded to an even length.
            if ((chunkSize & 1) == 1 && fs.Position < fs.Length)
                reader.ReadByte();
        }

        return data != null && format.IsPcm16 ? MixPcm16(data, format.Channels) : [];
    }

    private readonly record struct WavFormat(short AudioFormat, short Channels, int SampleRate, short BitsPerSample)
    {
        public bool IsPcm16 => AudioFormat == 1 && BitsPerSample == 16 && Channels > 0 && SampleRate > 0;
    }

    private static WavFormat ReadFormat(BinaryReader reader, int chunkSize)
    {
        var audioFormat = reader.ReadInt16();
        var channels = reader.ReadInt16();
        var sampleRate = reader.ReadInt32();
        reader.ReadInt32();
        reader.ReadInt16();
        var bitsPerSample = reader.ReadInt16();
        var extension = reader.ReadBytes(Math.Max(0, chunkSize - 16));

        // WAV: an extensible header, which macOS afconvert writes, keeps the real format in its extension.
        if (audioFormat == ExtensibleFormat && extension.Length >= 10)
            audioFormat = BitConverter.ToInt16(extension, 8);

        return new WavFormat(audioFormat, channels, sampleRate, bitsPerSample);
    }

    private static IEnumerable<float> MixPcm16(byte[] data, int channels)
    {
        for (int idx = 0; idx + 2 * channels <= data.Length;)
        {
            int sum = 0;
            for (int c = 0; c < channels; c++, idx += 2)
                sum += (short)(data[idx] | (data[idx + 1] << 8));
            yield return sum / channels / 32768f;
        }
    }

    public static IEnumerable<float> ReadMp3Mono(string path, out int sampleRate)
    {
        using (var start = File.OpenRead(path))
        {
            Span<byte> id = stackalloc byte[4];
            if (start.ReadAtLeast(id, id.Length, throwOnEndOfStream: false) == id.Length && id.SequenceEqual("RIFF"u8))
                throw new InvalidDataException("NLayer can loop forever on a RIFF file, so a WAV file named .mp3 is refused.");
        }

        var file = new MpegFile(path);
        sampleRate = file.SampleRate;
        return MixMp3(file);
    }

    private static IEnumerable<float> MixMp3(MpegFile file)
    {
        using (file)
        {
            var channels = file.Channels;
            if (channels <= 0) yield break;

            var buffer = new float[4096 * channels];
            int read;
            while ((read = file.ReadSamples(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i + channels <= read; i += channels)
                {
                    float sum = 0;
                    for (int c = 0; c < channels; c++)
                        sum += buffer[i + c];
                    yield return sum / channels;
                }
            }
        }
    }
}
