using Starward.Features.CloudBackup;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 云备份：文件命名与清理规则（<see cref="CloudBackupNaming"/>），以及 WebDAV 客户端（<see cref="WebDavClient"/>）对着本机的简易服务器收发。
/// </summary>
public class CloudBackupTests
{

    [Theory]
    [InlineData("dav.jianguoyun.com/dav", "https://dav.jianguoyun.com/dav/")]
    [InlineData(" https://dav.jianguoyun.com/dav/ ", "https://dav.jianguoyun.com/dav/")]
    [InlineData("http://192.168.1.2:5005", "http://192.168.1.2:5005/")]
    [InlineData("https://example.com/remote.php/dav/files/me", "https://example.com/remote.php/dav/files/me/")]
    public void Server_IsNormalized(string input, string expected)
    {
        Assert.True(WebDavClient.TryParseServer(input, out Uri server));
        Assert.Equal(expected, server.AbsoluteUri);
    }


    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://example.com/")]
    [InlineData("file:///C:/backup")]
    // 地址里带账号密码会被明文存进设置
    [InlineData("https://user:pass@example.com/")]
    [InlineData("https://example.com/dav?token=1")]
    public void Server_IsRejected(string input)
    {
        Assert.False(WebDavClient.TryParseServer(input, out _));
    }


    /// <summary>
    /// 列出的地址都能直接用：是 https，解析后和写的一样。
    /// </summary>
    [Fact]
    public void Providers_HaveValidAddresses()
    {
        Assert.Equal(WebDavProvider.All.Count, WebDavProvider.All.Select(x => x.Id).Distinct().Count());
        foreach (WebDavProvider provider in WebDavProvider.All)
        {
            Assert.True(WebDavClient.TryParseServer(provider.Address, out Uri server), provider.Id);
            Assert.Equal(Uri.UriSchemeHttps, server.Scheme);
            Assert.Equal(provider.Address, server.AbsoluteUri, ignoreCase: provider.IsTemplate);
        }
    }


    [Theory]
    [InlineData("https://YOUR-SERVER/remote.php/dav/files/USERNAME/", true)]
    [InlineData("https://cloud.example.com/remote.php/dav/files/USERNAME/", true)]
    [InlineData("https://YOUR-SERVER:5006/", true)]
    [InlineData("https://cloud.example.com/remote.php/dav/files/me/", false)]
    [InlineData("https://nas.local:5006/", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Provider_DetectsUneditedTemplate(string? address, bool expected)
    {
        Assert.Equal(expected, WebDavProvider.HasPlaceholder(address));
    }


    [Theory]
    [InlineData(null, "")]
    [InlineData("/", "")]
    [InlineData("/Moonward/", "Moonward")]
    [InlineData(@"备份\ Moonward ", "备份/Moonward")]
    [InlineData("../../etc/./Moonward", "etc/Moonward")]
    public void Folder_IsNormalized(string? input, string expected)
    {
        Assert.Equal(expected, WebDavClient.NormalizeFolder(input));
    }


    [Fact]
    public void FileName_RoundTrips()
    {
        var time = new DateTime(2026, 12, 27, 15, 30, 5);
        string name = CloudBackupNaming.GetFileName(time, "书房 PC");
        Assert.Equal("MoonwardBackup_20261227_153005@书房 PC.7z", name);
        Assert.True(CloudBackupNaming.TryParse(new WebDavFile(name, 10), out CloudBackupFile backup));
        Assert.Equal(time, backup.Time);
        Assert.Equal("书房 PC", backup.Device);
    }


    [Fact]
    public void LocalBackupName_IsRecognizedWithoutDevice()
    {
        Assert.True(CloudBackupNaming.TryParse(new WebDavFile("MoonwardBackup_20261227_153005.7z", null), out CloudBackupFile backup));
        Assert.Null(backup.Device);
        Assert.False(CloudBackupNaming.TryParse(new WebDavFile("photo.7z", null), out _));
        Assert.False(CloudBackupNaming.TryParse(new WebDavFile("MoonwardBackup_20269999_153005@PC.7z", null), out _));
    }


    [Fact]
    public void Prune_OnlyTouchesOwnOldBackups()
    {
        var start = new DateTime(2026, 1, 1);
        List<WebDavFile> files = Enumerable.Range(0, 12).Select(x => new WebDavFile(CloudBackupNaming.GetFileName(start.AddDays(x), "PC-A"), 1))
            .Concat(Enumerable.Range(0, 12).Select(x => new WebDavFile(CloudBackupNaming.GetFileName(start.AddDays(x), "PC-B"), 1)))
            .Append(new WebDavFile("MoonwardBackup_20200101_000000.7z", 1))
            .Append(new WebDavFile("note.txt", 1))
            .ToList();
        Assert.Equal(
            [CloudBackupNaming.GetFileName(start.AddDays(1), "PC-A"), CloudBackupNaming.GetFileName(start, "PC-A")],
            CloudBackupNaming.GetFilesToPrune(files, "pc-a"));
    }


    [Fact]
    public void ParseFiles_HandlesPrefixesAndFullAddresses()
    {
        const string xml = """
            <?xml version="1.0"?>
            <D:multistatus xmlns:D="DAV:">
              <D:response><D:href>/dav/Moonward/</D:href><D:propstat><D:prop><D:resourcetype><D:collection/></D:resourcetype></D:prop></D:propstat></D:response>
              <D:response><D:href>/dav/Moonward/sub</D:href><D:propstat><D:prop><D:resourcetype><D:collection/></D:resourcetype></D:prop></D:propstat></D:response>
              <D:response><D:href>https://example.com/dav/Moonward/a%40%E4%B9%A6.7z</D:href><D:propstat><D:prop><D:resourcetype/><D:getcontentlength>12</D:getcontentlength></D:prop></D:propstat></D:response>
              <D:response><D:href>/dav/Moonward/b.7z</D:href><D:propstat><D:prop><D:resourcetype/></D:prop></D:propstat></D:response>
            </D:multistatus>
            """;
        Assert.Equal([new WebDavFile("a@书.7z", 12), new WebDavFile("b.7z", null)], WebDavClient.ParseFiles(new MemoryStream(Encoding.UTF8.GetBytes(xml))));
    }



    [Fact]
    public async Task Client_CreatesFolderAndTransfersFiles()
    {
        using var server = new TestServer();
        using WebDavClient client = server.CreateClient("备份/Moonward");
        Assert.Null(await client.ListAsync());
        await client.CheckWritableAsync();
        // 测试文件用完要删掉
        Assert.Empty((await client.ListAsync())!);

        byte[] data = Enumerable.Range(0, 300_000).Select(x => (byte)x).ToArray();
        await client.UploadAsync("a@书房 #1.7z", new MemoryStream(data));
        Assert.Equal([new WebDavFile("a@书房 #1.7z", data.Length)], await client.ListAsync());

        var target = new MemoryStream();
        await client.DownloadAsync("a@书房 #1.7z", target);
        Assert.Equal(data, target.ToArray());

        await client.DeleteAsync("a@书房 #1.7z");
        await client.DeleteAsync("a@书房 #1.7z");
        Assert.Empty((await client.ListAsync())!);
    }


    [Fact]
    public async Task Client_SupportsDigestAndResendsBody()
    {
        // Digest 每次请求都要先收到质询，上传的内容会再发一次，不能因此丢失
        using var server = new TestServer { UseDigest = true };
        using WebDavClient client = server.CreateClient("Moonward");
        await client.EnsureFolderAsync();
        byte[] data = Enumerable.Range(0, 300_000).Select(x => (byte)(x * 7)).ToArray();
        await client.UploadAsync("a.7z", new MemoryStream(data));
        var target = new MemoryStream();
        await client.DownloadAsync("a.7z", target);
        Assert.Equal(data, target.ToArray());
    }


    [Fact]
    public async Task Client_ReportsWrongPassword()
    {
        using var server = new TestServer();
        using var client = new WebDavClient(server.Address, "Moonward", "user", "wrong", "Test/1.0");
        Assert.Equal(nameof(WebDavErrorKind.Unauthorized), await GetErrorAsync(() => client.CheckWritableAsync()));
    }


    [Theory]
    [InlineData(200, nameof(WebDavErrorKind.NotWebDav))]
    [InlineData(301, nameof(WebDavErrorKind.Redirected))]
    [InlineData(403, nameof(WebDavErrorKind.Forbidden))]
    [InlineData(405, nameof(WebDavErrorKind.NotWebDav))]
    [InlineData(500, nameof(WebDavErrorKind.Failed))]
    [InlineData(502, nameof(WebDavErrorKind.ConnectFailed))]
    [InlineData(503, nameof(WebDavErrorKind.TooManyRequests))]
    [InlineData(507, nameof(WebDavErrorKind.StorageFull))]
    public async Task Client_MapsStatusCodes(int status, string expected)
    {
        using var server = new TestServer { ForcedStatus = status };
        using WebDavClient client = server.CreateClient("Moonward");
        Assert.Equal(expected, await GetErrorAsync(() => client.CheckWritableAsync()));
    }


    [Fact]
    public async Task Client_ReportsUnreachableServer()
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        using var client = new WebDavClient(new Uri($"http://127.0.0.1:{port}/dav/"), "Moonward", "user", "pass", "Test/1.0");
        Assert.Equal(nameof(WebDavErrorKind.ConnectFailed), await GetErrorAsync(() => client.CheckWritableAsync()));
    }


    private static async Task<string> GetErrorAsync(Func<Task> action)
    {
        WebDavException ex = await Assert.ThrowsAsync<WebDavException>(action);
        return ex.Kind.ToString();
    }



    /// <summary>
    /// 只够测试用的 WebDAV 服务器：内容放在内存里，Basic 验证，账号 user / pass。
    /// </summary>
    private sealed class TestServer : IDisposable
    {

        private readonly HttpListener _listener = new();

        private readonly ConcurrentDictionary<string, byte[]> _files = new();

        private readonly ConcurrentDictionary<string, bool> _folders = new() { ["/dav/"] = true };


        public Uri Address { get; }

        /// <summary>改用 Digest 验证，只核对账号与格式，不核对摘要。</summary>
        public bool UseDigest { get; init; }

        /// <summary>不为空时，通过验证的请求一律回应这个状态码。</summary>
        public int? ForcedStatus { get; init; }


        public TestServer()
        {
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                Address = new Uri($"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/dav/");
            }
            _listener.Prefixes.Add($"http://localhost:{Address.Port}/");
            _listener.Start();
            _ = Task.Run(RunAsync);
        }


        public WebDavClient CreateClient(string folder) => new(Address, folder, "user", "pass", "Test/1.0");


        public void Dispose() => _listener.Close();


        private async Task RunAsync()
        {
            while (_listener.IsListening)
            {
                try
                {
                    HttpListenerContext context = await _listener.GetContextAsync();
                    await HandleAsync(context.Request, context.Response);
                    context.Response.Close();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
            }
        }


        private async Task HandleAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            var body = new MemoryStream();
            await request.InputStream.CopyToAsync(body);
            string authorization = request.Headers["Authorization"] ?? "";
            bool authorized = UseDigest
                ? authorization.StartsWith("Digest ") && authorization.Contains("username=\"user\"") && authorization.Contains($"uri=\"{request.Url!.PathAndQuery}\"")
                : authorization == $"Basic {Convert.ToBase64String("user:pass"u8)}";
            if (!authorized)
            {
                response.StatusCode = 401;
                response.AddHeader("WWW-Authenticate", UseDigest ? "Digest realm=\"test\", nonce=\"abc123\", qop=\"auth\", algorithm=MD5" : "Basic realm=\"test\"");
                return;
            }
            if (ForcedStatus is int status)
            {
                response.StatusCode = status;
                if (status is 301)
                {
                    response.AddHeader("Location", "https://example.com/");
                }
                return;
            }
            string path = request.Url!.AbsolutePath;
            string parent = path[..(path.TrimEnd('/').LastIndexOf('/') + 1)];
            switch (request.HttpMethod)
            {
                case "PROPFIND" when _folders.ContainsKey(path):
                    response.StatusCode = 207;
                    var items = _files.Where(x => x.Key.StartsWith(path) && !x.Key[path.Length..].Contains('/'))
                        .Select(x => $"<d:response><d:href>{x.Key}</d:href><d:propstat><d:prop><d:resourcetype/><d:getcontentlength>{x.Value.Length}</d:getcontentlength></d:prop></d:propstat></d:response>");
                    string xml = $"<d:multistatus xmlns:d=\"DAV:\"><d:response><d:href>{path}</d:href><d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype></d:prop></d:propstat></d:response>{string.Concat(items)}</d:multistatus>";
                    await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(xml));
                    break;
                case "MKCOL" when _folders.ContainsKey(path):
                    response.StatusCode = 405;
                    break;
                case "MKCOL" when _folders.ContainsKey(parent):
                    _folders[path] = true;
                    response.StatusCode = 201;
                    break;
                case "MKCOL":
                    response.StatusCode = 409;
                    break;
                case "PUT" when _folders.ContainsKey(parent):
                    _files[path] = body.ToArray();
                    response.StatusCode = 201;
                    break;
                case "GET" when _files.TryGetValue(path, out byte[]? data):
                    await response.OutputStream.WriteAsync(data);
                    break;
                case "DELETE" when _files.TryRemove(path, out _):
                    response.StatusCode = 204;
                    break;
                default:
                    response.StatusCode = 404;
                    break;
            }
        }

    }

}
