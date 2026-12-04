using System.Text;
using Apm.AnsibleTooling.Processes;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// Finding 7: combined output (one buffer for stdout and stderr) decodes each stream on its own, so a multi-byte
/// character split across reads is never broken by a chunk of the other stream, and the cap cuts at a character
/// boundary. Runs on the host and in CI (no process: the pipe targets are fed from streams).
/// </summary>
public sealed class CappedOutputBufferTests
{
    [Fact]
    public async Task A_character_split_across_reads_survives_interleaved_output_of_the_other_stream()
    {
        var buffer = new CappedOutputBuffer(1024);
        var zDot = Encoding.UTF8.GetBytes("ż"); // C5 BC
        var stdoutFirstHalfRead = new TaskCompletionSource();
        var stderrDone = new TaskCompletionSource();

        // stdout delivers the first byte of "ż", waits until stderr has written "E", then the second byte.
        var stdout = new ScriptedStream(
            () => { stdoutFirstHalfRead.SetResult(); return Task.FromResult<byte[]>([zDot[0]]); },
            async () => { await stderrDone.Task; return [zDot[1], (byte)'\n']; });
        var stderr = new ScriptedStream(
            async () => { await stdoutFirstHalfRead.Task; return "E\n"u8.ToArray(); },
            () => { stderrDone.SetResult(); return Task.FromResult(Array.Empty<byte>()); });

        var ct = TestContext.Current.CancellationToken;
        await Task.WhenAll(buffer.Target.CopyFromAsync(stdout, ct), buffer.Target.CopyFromAsync(stderr, ct));

        var text = buffer.GetText();
        Assert.DoesNotContain('�', text);
        Assert.Equal(["E", "ż"], text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));
        Assert.False(buffer.LimitExceeded);
    }

    [Theory]
    [InlineData("aż", 2, "a")]
    [InlineData("aży", 3, "aż")]
    [InlineData("a🚀b", 4, "a")]
    [InlineData("a🚀b", 5, "a🚀")]
    public async Task The_cap_cuts_at_a_character_boundary(string text, int limit, string expected)
    {
        var buffer = new CappedOutputBuffer(limit);

        await buffer.Target.CopyFromAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), TestContext.Current.CancellationToken);

        Assert.Equal(expected, buffer.GetText());
        Assert.True(buffer.LimitExceeded);
    }

    [Fact]
    public async Task Output_within_the_cap_is_complete_even_when_read_one_byte_at_a_time()
    {
        var bytes = Encoding.UTF8.GetBytes("Zażółć 🚀 ok\n");
        var buffer = new CappedOutputBuffer(bytes.Length);
        var reads = bytes.Select(b => (Func<Task<byte[]>>)(() => Task.FromResult(new[] { b }))).ToArray();

        await buffer.Target.CopyFromAsync(new ScriptedStream(reads), TestContext.Current.CancellationToken);

        Assert.Equal("Zażółć 🚀 ok\n", buffer.GetText());
        Assert.False(buffer.LimitExceeded);
    }

    /// <summary>A read-only stream whose reads return the scripted chunks in order, then end of stream.</summary>
    private sealed class ScriptedStream(params Func<Task<byte[]>>[] reads) : Stream
    {
        private int _next;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_next >= reads.Length)
            {
                return 0;
            }

            var chunk = await reads[_next++]();
            if (chunk.Length == 0)
            {
                return 0;
            }

            chunk.CopyTo(buffer);
            return chunk.Length;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
