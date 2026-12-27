using NLayer;

namespace BatteryNotifier.Core.Utils;

/// <summary>
/// Decodes an audio file to a stream of normalized mono samples (-1..1) plus its sample rate, for
/// analysis (e.g. loudness envelopes) rather than playback. WAV is parsed directly; MP3 via
/// NLayer — both pure-managed, no external tool or COM dependency, so they work on every OS and
/// under any publish configuration (unlike NAudio's MediaFoundationReader, which MP3 playback
/// deliberately avoids for the same reason — see SoundManager.CreateReaderStream).
/// </summary>
public static class AudioDecode
{
    /// <summary>Reads a 16-bit PCM WAV file. Yields nothing if the file can't be parsed.</summary>
    public static IEnumerable<float> ReadWavMono(string path, out int sampleRate)
    {
        sampleRate = 0;
        using var fs = File.OpenRead(path);
        using var reader = new BinaryReader(fs);

        if (new string(reader.ReadChars(4)) != "RIFF") return [];
        reader.ReadInt32();                                   // overall size
        if (new string(reader.ReadChars(4)) != "WAVE") return [];

        short audioFormat = 0, channels = 0, bitsPerSample = 0;
        byte[]? data = null;

        while (fs.Position + 8 <= fs.Length)
        {
            var chunkId = new string(reader.ReadChars(4));
            int chunkSize = reader.ReadInt32();
            if (chunkSize < 0 || fs.Position + chunkSize > fs.Length + 1) break;

            if (chunkId == "fmt ")
            {
                audioFormat = reader.ReadInt16();
                channels = reader.ReadInt16();
                sampleRate = reader.ReadInt32();
                reader.ReadInt32();                           // byte rate
                reader.ReadInt16();                           // block align
                bitsPerSample = reader.ReadInt16();
                if (chunkSize > 16) reader.ReadBytes(chunkSize - 16); // fmt extension
            }
            else if (chunkId == "data")
            {
                data = reader.ReadBytes(chunkSize);
            }
            else
            {
                reader.ReadBytes(chunkSize);                  // skip unknown chunk
            }

            if ((chunkSize & 1) == 1 && fs.Position < fs.Length)
                reader.ReadByte();                            // chunks are word-aligned
        }

        if (data == null || sampleRate <= 0 || channels <= 0 || audioFormat != 1 || bitsPerSample != 16)
            return [];

        return MixPcm16(data, channels);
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

    /// <summary>
    /// Decodes an MP3 file via NLayer while the result is enumerated, so only as much as the caller
    /// reads. Yields nothing if the file can't be parsed.
    /// </summary>
    public static IEnumerable<float> ReadMp3Mono(string path, out int sampleRate)
    {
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
