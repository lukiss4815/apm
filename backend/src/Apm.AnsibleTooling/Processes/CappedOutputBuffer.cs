using System.Text;
using CliWrap;

namespace Apm.AnsibleTooling.Processes;

/// <summary>
/// Collects process output as text up to a limit in UTF-8 bytes. Beyond the limit the rest is read and discarded (so
/// the process never blocks on a full pipe) and <see cref="LimitExceeded"/> is set; the kept text ends at a character
/// boundary. Whether the partial text may be used is the caller's rule: ansible-doc and ansible-lint stdout are tool
/// failures then, syntax-check output is simply truncated (§7.2).
/// One instance may serve as the target of both stdout and stderr (combined output): every stream gets its own UTF-8
/// decoder, so a character split across reads is never broken by output of the other stream, and appends are serialized.
/// </summary>
internal sealed class CappedOutputBuffer(int limitBytes)
{
    private readonly StringBuilder _text = new();
    private readonly Lock _lock = new();
    private int _bytes;

    public bool LimitExceeded { get; private set; }

    /// <summary>A new pipe target for one stream (each call has its own decoder).</summary>
    public PipeTarget Target => PipeTarget.Create(async (source, cancellationToken) =>
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var chunk = new byte[81920];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(chunk.Length)];
        int read;
        while ((read = await source.ReadAsync(chunk, cancellationToken)) > 0)
        {
            var count = decoder.GetChars(chunk, 0, read, chars, 0, flush: false);
            Append(chars.AsSpan(0, count));
        }

        // An incomplete sequence at the end of the stream becomes U+FFFD, as a one-shot decode would make it.
        var rest = decoder.GetChars([], 0, 0, chars, 0, flush: true);
        Append(chars.AsSpan(0, rest));
    });

    public string GetText()
    {
        lock (_lock)
        {
            return _text.ToString();
        }
    }

    private void Append(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return;
        }

        lock (_lock)
        {
            if (LimitExceeded)
            {
                return;
            }

            var size = Encoding.UTF8.GetByteCount(text);
            if (_bytes + size <= limitBytes)
            {
                _text.Append(text);
                _bytes += size;
                return;
            }

            LimitExceeded = true;

            // Keep whole characters (surrogate pairs together) while they fit.
            var index = 0;
            while (index < text.Length)
            {
                var length = char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]) ? 2 : 1;
                var charSize = Encoding.UTF8.GetByteCount(text.Slice(index, length));
                if (_bytes + charSize > limitBytes)
                {
                    break;
                }

                _bytes += charSize;
                index += length;
            }

            _text.Append(text[..index]);
        }
    }
}
