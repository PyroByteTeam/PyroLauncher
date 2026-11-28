using System.Buffers.Binary;
using NLayer;
using NVorbis;
using PyroLauncher.Core;

namespace PyroLauncher.UI;

/// <summary>A short sound as interleaved 16-bit samples, decoded from WAV (the built-in sounds), MP3 or OGG Vorbis.</summary>
public sealed record AudioClip(short[] Samples, int Rate, int Channels)
{
    /// <summary>Uploaded sounds are cut off here: these are short cues, not music.</summary>
    public const int MaxSeconds = 5;

    /// <summary>Decodes by extension. Throws <see cref="InvalidDataException"/> when the data isn't that kind of audio.</summary>
    public static AudioClip Decode(Stream stream, string extension)
    {
        try
        {
            var clip = extension.ToLowerInvariant() switch
            {
                ".wav" => Wav(stream),
                ".mp3" => Mp3(stream),
                ".ogg" => Ogg(stream),
                _ => throw new InvalidDataException(L.T("Only MP3 and OGG files can be used.")),
            };
            if (clip.Samples.Length == 0 || clip.Channels is < 1 or > 2 || clip.Rate is < 8000 or > 192000)
                throw new InvalidDataException(L.T("This file can't be played. Use an MP3 or OGG (Vorbis) file, mono or stereo."));
            return clip;
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException(L.T("This file can't be played. Use an MP3 or OGG (Vorbis) file, mono or stereo."), ex);
        }
    }

    /// <summary>The built-in sounds and the files handed to command line players: 16-bit PCM.</summary>
    private static AudioClip Wav(Stream stream)
    {
        var ms = new MemoryStream();
        stream.CopyTo(ms);
        var data = ms.ToArray().AsSpan();
        int rate = 0, channels = 0, bits = 0;
        for (var at = 12; at + 8 <= data.Length;)
        {
            var id = data.Slice(at, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(data[(at + 4)..]);
            if (size < 0 || at + 8 + size > data.Length) break;
            var body = data.Slice(at + 8, size);
            if (id.SequenceEqual("fmt "u8))
            {
                channels = BinaryPrimitives.ReadInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadInt16LittleEndian(body[14..]);
            }
            else if (id.SequenceEqual("data"u8) && bits == 16)
            {
                var samples = new short[size / 2];
                for (var i = 0; i < samples.Length; i++) samples[i] = BinaryPrimitives.ReadInt16LittleEndian(body[(i * 2)..]);
                return new AudioClip(samples, rate, channels);
            }
            at += 8 + size + (size & 1);
        }
        throw new InvalidDataException("Not a 16-bit PCM WAV file");
    }

    private static AudioClip Mp3(Stream stream)
    {
        using var file = new MpegFile(stream);
        return Read(file.SampleRate, file.Channels, buffer => file.ReadSamples(buffer, 0, buffer.Length));
    }

    private static AudioClip Ogg(Stream stream)
    {
        using var reader = new VorbisReader(stream, false);
        return Read(reader.SampleRate, reader.Channels, buffer => reader.ReadSamples(buffer, 0, buffer.Length));
    }

    private static AudioClip Read(int rate, int channels, Func<float[], int> read)
    {
        if (channels is < 1 or > 2 || rate is < 8000 or > 192000) return new AudioClip([], rate, channels);
        var limit = rate * channels * MaxSeconds;
        var samples = new List<short>();
        var buffer = new float[4096 * channels];
        int count;
        while (samples.Count < limit && (count = read(buffer)) > 0)
            for (var i = 0; i < count && samples.Count < limit; i++)
                samples.Add((short)Math.Round(Math.Clamp(buffer[i], -1f, 1f) * 32767));
        return new AudioClip([.. samples], rate, channels);
    }

    /// <summary>A copy at <paramref name="gain"/> (0-1).</summary>
    public AudioClip Scaled(double gain)
    {
        var samples = new short[Samples.Length];
        for (var i = 0; i < samples.Length; i++) samples[i] = (short)Math.Round(Samples[i] * Math.Clamp(gain, 0, 1));
        return this with { Samples = samples };
    }

    public byte[] ToPcmBytes()
    {
        var bytes = new byte[Samples.Length * 2];
        for (var i = 0; i < Samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), Samples[i]);
        return bytes;
    }

    public byte[] ToWav()
    {
        var pcm = ToPcmBytes();
        var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + pcm.Length);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)Channels);
        w.Write(Rate);
        w.Write(Rate * Channels * 2);
        w.Write((short)(Channels * 2));
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(pcm.Length);
        w.Write(pcm);
        return ms.ToArray();
    }
}
