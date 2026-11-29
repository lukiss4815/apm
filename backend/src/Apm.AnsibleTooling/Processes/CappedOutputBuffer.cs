using System.Text;
using CliWrap;

namespace Apm.AnsibleTooling.Processes;

/// <summary>
/// Collects a process stream up to a byte limit. Beyond the limit the rest is read and discarded (so the process never
/// blocks on a full pipe) and <see cref="LimitExceeded"/> is set; callers must then not use the partial text.
/// </summary>
internal sealed class CappedOutputBuffer(int limitBytes)
{
    private readonly MemoryStream _buffer = new();

    public bool LimitExceeded { get; private set; }

    public PipeTarget Target => PipeTarget.Create(async (source, cancellationToken) =>
    {
        var chunk = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(chunk, cancellationToken)) > 0)
        {
            var room = limitBytes - (int)_buffer.Length;
            if (read > room)
            {
                LimitExceeded = true;
                if (room > 0)
                {
                    _buffer.Write(chunk, 0, room);
                }

                continue;
            }

            _buffer.Write(chunk, 0, read);
        }
    });

    public string GetText() => Encoding.UTF8.GetString(_buffer.GetBuffer(), 0, (int)_buffer.Length);
}
