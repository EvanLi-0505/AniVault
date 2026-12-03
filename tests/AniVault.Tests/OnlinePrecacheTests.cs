using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using AniVault.Playback;
using AniVault.Services;

namespace AniVault.Tests;

public sealed class OnlinePrecacheTests
{
    [Fact]
    public async Task ReaderSeeksOnDiskAndDoesNotDownloadTheSameBlockTwice()
    {
        using var library = new TestLibrary();
        var handler = new RangeFactory();
        var cache = new OnlinePrecache(library.Paths, handler, new SettingsService(library));
        var address = new Uri("https://media.example/video.mp4");
        var folder = Path.Combine(library.Paths.CacheDirectory, "OnlinePlayback");

        using (var input = await cache.OpenAsync(address, new(address), CancellationToken.None))
        {
            Assert.NotNull(input);
            Assert.True(input.Input.Open(out var length));
            Assert.Equal((ulong)(OnlinePrecache.BlockSize + 96), length);
            var buffer = Marshal.AllocHGlobal(16);
            try
            {
                for (var i = 0; i < 2; i++)
                {
                    Assert.True(input.Input.Seek(OnlinePrecache.BlockSize + 7));
                    Assert.Equal(16, input.Input.Read(buffer, 16));
                    Assert.Equal(13, Marshal.ReadByte(buffer));
                }
                Assert.True(input.Input.Seek(2));
                Assert.Equal(16, input.Input.Read(buffer, 16));
                Assert.Equal(2, Marshal.ReadByte(buffer));
                Assert.Equal([0L, OnlinePrecache.BlockSize], handler.Offsets.Order());
                Assert.Equal((long)length, input.BytesReceived);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        Assert.Empty(Directory.EnumerateFiles(folder));
    }

    [Fact]
    public async Task FallsBackWithoutStoringMediaWhenRangeIsUnavailable()
    {
        using var library = new TestLibrary();
        var handler = new RangeFactory(supportRange: false);
        var cache = new OnlinePrecache(library.Paths, handler, new SettingsService(library));
        var address = new Uri("https://media.example/video.webm");
        Assert.Null(await cache.OpenAsync(address, new(address), CancellationToken.None));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(library.Paths.CacheDirectory, "OnlinePlayback")));
    }

    private sealed class RangeFactory(bool supportRange = true) : IHttpClientFactory
    {
        public ConcurrentBag<long> Offsets { get; } = [];
        public HttpClient CreateClient(string name) => new(new Handler(this, supportRange));
    }

    private sealed class Handler(RangeFactory owner, bool supportRange) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var range = Assert.Single(request.Headers.Range!.Ranges);
            var length = OnlinePrecache.BlockSize + 96;
            var start = range.From!.Value;
            var end = Math.Min(length - 1, range.To!.Value);
            owner.Offsets.Add(start);
            var data = new byte[end - start + 1];
            Array.Fill(data, start == 0 ? (byte)2 : (byte)13);
            var response = new HttpResponseMessage(supportRange ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(data),
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, length);
            return Task.FromResult(response);
        }
    }
}
