using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Starward.Features.CloudBackup;

/// <summary>
/// 只操作一个文件夹的 WebDAV 客户端：建文件夹、列文件、上传、下载、删除。
/// 不依赖 WinUI 与数据库，便于单元测试。
/// </summary>
/// <remarks>
/// 账号密码只发给用户填的那个地址：凭据按地址前缀登记，且不跟随跳转。
/// 支持 Basic 与 Digest 两种验证，不登记 NTLM / Negotiate，免得把 Windows 登录信息发出去。
/// </remarks>
internal sealed class WebDavClient : IDisposable
{

    private static readonly HttpMethod PropFind = new("PROPFIND");

    private static readonly HttpMethod MkCol = new("MKCOL");

    private static readonly XNamespace Dav = "DAV:";

    /// <summary>不传文件内容的请求的时限。</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>上传、下载的时限。备份通常不到几 MB，慢速网络也够用。</summary>
    private static readonly TimeSpan TransferTimeout = TimeSpan.FromMinutes(5);

    private const string PropFindBody = """
        <?xml version="1.0" encoding="utf-8"?>
        <d:propfind xmlns:d="DAV:"><d:prop><d:resourcetype/><d:getcontentlength/></d:prop></d:propfind>
        """;


    private readonly HttpClient _httpClient;

    private readonly Uri _server;

    private readonly string[] _folderSegments;

    /// <summary>目标文件夹的地址，以 <c>/</c> 结尾：不少服务器对不带斜杠的文件夹地址回应跳转。</summary>
    private readonly Uri _folderUri;


    /// <summary>
    /// 创建客户端，不发请求。
    /// </summary>
    /// <param name="server">服务器地址，用 <see cref="TryParseServer"/> 得到。</param>
    /// <param name="folder">服务器上的文件夹，可以有多级；为空表示服务器地址本身。</param>
    /// <param name="userName">账号。</param>
    /// <param name="password">密码或应用密码。</param>
    /// <param name="userAgent">请求的 User-Agent。</param>
    public WebDavClient(Uri server, string? folder, string userName, string password, string userAgent)
    {
        _server = server;
        _folderSegments = SplitFolder(folder);
        _folderUri = GetFolderUri(_folderSegments.Length);
        var credential = new NetworkCredential(userName, password);
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PreAuthenticate = true,
            Credentials = new CredentialCache
            {
                { server, "Basic", credential },
                { server, "Digest", credential },
            },
        };
        // 时限按请求类型分别控制
        _httpClient = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _httpClient.DefaultRequestHeaders.UserAgent.TryParseAdd(userAgent);
    }


    public void Dispose()
    {
        _httpClient.Dispose();
    }



    #region 地址



    /// <summary>
    /// 解析用户填的服务器地址：没写协议时按 https，统一成以 <c>/</c> 结尾。
    /// </summary>
    /// <param name="text">用户输入。</param>
    /// <param name="server">服务器地址。</param>
    /// <returns>是 http / https 地址，且不含账号密码、查询参数时返回 true。</returns>
    public static bool TryParseServer(string? text, out Uri server)
    {
        server = null!;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = $"https://{text}";
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }
        server = uri.AbsolutePath.EndsWith('/') ? uri : new Uri($"{uri.AbsoluteUri}/");
        return true;
    }


    /// <summary>
    /// 整理用户填的文件夹：统一用 <c>/</c> 分隔，去掉多余的斜杠与空格。
    /// </summary>
    /// <param name="folder">用户输入。</param>
    /// <returns>整理后的文件夹，如 <c>Backup/Moonward</c>。</returns>
    public static string NormalizeFolder(string? folder)
    {
        return string.Join('/', SplitFolder(folder));
    }


    private static string[] SplitFolder(string? folder)
    {
        // 「.」「..」会被 Uri 当成相对路径，跑到所填地址之外
        return (folder ?? "").Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                             .Where(x => x is not "." and not "..")
                             .ToArray();
    }


    /// <summary>
    /// 前 <paramref name="depth"/> 级文件夹的地址。
    /// </summary>
    private Uri GetFolderUri(int depth)
    {
        string path = string.Concat(_folderSegments.Take(depth).Select(x => $"{Uri.EscapeDataString(x)}/"));
        return path.Length == 0 ? _server : new Uri(_server, path);
    }


    private Uri GetFileUri(string name)
    {
        // 文件名里可能有冒号等字符，加上「./」免得被当成带协议的地址
        return new Uri(_folderUri, $"./{Uri.EscapeDataString(name)}");
    }



    #endregion




    #region 操作



    /// <summary>
    /// 确认能连上，并且能在文件夹里写入和删除文件。文件夹不存在时创建。
    /// </summary>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="WebDavException">连不上、账号不对或没有写入权限。</exception>
    public async Task CheckWritableAsync(CancellationToken cancellationToken = default)
    {
        await EnsureFolderAsync(cancellationToken).ConfigureAwait(false);
        // 有的服务可以给应用密码只读权限，只列文件看不出来
        string name = $"moonward_test_{Guid.NewGuid():N}.txt";
        using (var stream = new MemoryStream("Moonward"u8.ToArray()))
        {
            await UploadAsync(name, stream, cancellationToken).ConfigureAwait(false);
        }
        await DeleteAsync(name, cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// 文件夹不存在时逐级创建。
    /// </summary>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="WebDavException">请求失败，或服务器地址本身不存在。</exception>
    public async Task EnsureFolderAsync(CancellationToken cancellationToken = default)
    {
        if (await ListAsync(cancellationToken).ConfigureAwait(false) is not null)
        {
            return;
        }
        for (int depth = 1; depth <= _folderSegments.Length; depth++)
        {
            using var request = new HttpRequestMessage(MkCol, GetFolderUri(depth));
            using HttpResponseMessage response = await SendAsync(request, RequestTimeout, cancellationToken).ConfigureAwait(false);
            // 405：这一级已经存在
            if (!response.IsSuccessStatusCode && response.StatusCode is not HttpStatusCode.MethodNotAllowed)
            {
                throw CreateException(response);
            }
        }
        if (await ListAsync(cancellationToken).ConfigureAwait(false) is null)
        {
            throw new WebDavException(WebDavErrorKind.NotFound);
        }
    }


    /// <summary>
    /// 列出文件夹里的文件，不含子文件夹。
    /// </summary>
    /// <param name="cancellationToken">取消。</param>
    /// <returns>文件列表；文件夹不存在时为 null。</returns>
    /// <exception cref="WebDavException">请求失败，或对方不是 WebDAV 服务。</exception>
    public async Task<List<WebDavFile>?> ListAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(PropFind, _folderUri)
        {
            Content = new StringContent(PropFindBody, Encoding.UTF8, "application/xml"),
        };
        request.Headers.Add("Depth", "1");
        using HttpResponseMessage response = await SendAsync(request, RequestTimeout, cancellationToken).ConfigureAwait(false);
        // 上一级也不存在时，有的服务回应 409
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict)
        {
            return null;
        }
        if (response.StatusCode is not HttpStatusCode.MultiStatus)
        {
            // 普通网页会对不认识的请求方法照常返回 200
            throw response.IsSuccessStatusCode ? new WebDavException(WebDavErrorKind.NotWebDav) : CreateException(response);
        }
        try
        {
            using var stream = new MemoryStream(await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false));
            return ParseFiles(stream);
        }
        catch (XmlException ex)
        {
            throw new WebDavException(WebDavErrorKind.NotWebDav, ex.Message, ex);
        }
    }


    /// <summary>
    /// 从 PROPFIND 的回应里取出文件。
    /// </summary>
    /// <param name="stream">回应内容。</param>
    /// <returns>文件列表，不含文件夹。</returns>
    /// <exception cref="XmlException">内容不是 XML。</exception>
    internal static List<WebDavFile> ParseFiles(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var files = new List<WebDavFile>();
        foreach (XElement item in XDocument.Load(reader).Descendants(Dav + "response"))
        {
            string? href = item.Element(Dav + "href")?.Value.Trim();
            if (string.IsNullOrEmpty(href) || href.EndsWith('/') || item.Descendants(Dav + "collection").Any())
            {
                continue;
            }
            // href 可能是完整地址，也可能只有路径，只取最后一段
            string name = Uri.UnescapeDataString(href[(href.LastIndexOf('/') + 1)..]);
            string? length = item.Descendants(Dav + "getcontentlength").FirstOrDefault()?.Value;
            files.Add(new WebDavFile(name, long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out long size) ? size : null));
        }
        return files;
    }


    /// <summary>
    /// 上传文件，同名文件会被覆盖。
    /// </summary>
    /// <param name="name">文件名。</param>
    /// <param name="content">文件内容，必须能定位：验证方式为 Digest 时要重发一次。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="WebDavException">上传失败。</exception>
    public async Task UploadAsync(string name, Stream content, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, GetFileUri(name)) { Content = new StreamContent(content) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using HttpResponseMessage response = await SendAsync(request, TransferTimeout, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateException(response);
        }
    }


    /// <summary>
    /// 下载文件。
    /// </summary>
    /// <param name="name">文件名。</param>
    /// <param name="destination">写入的目标。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="WebDavException">下载失败，或收到的内容不完整。</exception>
    public async Task DownloadAsync(string name, Stream destination, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, GetFileUri(name));
        using HttpResponseMessage response = await SendAsync(request, TransferTimeout, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateException(response);
        }
        await response.Content.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// 删除文件，文件本来就不存在时视为成功。
    /// </summary>
    /// <param name="name">文件名。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="WebDavException">删除失败。</exception>
    public async Task DeleteAsync(string name, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, GetFileUri(name));
        using HttpResponseMessage response = await SendAsync(request, RequestTimeout, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && response.StatusCode is not HttpStatusCode.NotFound)
        {
            throw CreateException(response);
        }
    }



    #endregion




    #region 请求与错误



    /// <summary>
    /// 发送请求并读完回应内容，把网络层的异常统一成 <see cref="WebDavException"/>。
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            // 默认读完整个回应才返回，时限因此也覆盖下载内容的过程
            return await _httpClient.SendAsync(request, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WebDavException(WebDavErrorKind.Timeout, ex.Message, ex);
        }
        catch (HttpRequestException ex)
        {
            WebDavErrorKind kind = ex.HttpRequestError is HttpRequestError.SecureConnectionError ? WebDavErrorKind.SecureConnection : WebDavErrorKind.ConnectFailed;
            throw new WebDavException(kind, ex.InnerException?.Message ?? ex.Message, ex);
        }
    }


    private WebDavException CreateException(HttpResponseMessage response)
    {
        int status = (int)response.StatusCode;
        WebDavErrorKind kind = status switch
        {
            401 => WebDavErrorKind.Unauthorized,
            403 => WebDavErrorKind.Forbidden,
            404 or 409 => WebDavErrorKind.NotFound,
            // 坚果云请求过于频繁时回应 503
            429 or 503 => WebDavErrorKind.TooManyRequests,
            413 or 507 => WebDavErrorKind.StorageFull,
            405 or 501 => WebDavErrorKind.NotWebDav,
            // 经过代理时，连不上服务器由代理回应 502 / 504
            502 or 504 => WebDavErrorKind.ConnectFailed,
            >= 300 and < 400 => WebDavErrorKind.Redirected,
            _ => WebDavErrorKind.Failed,
        };
        string message = kind is WebDavErrorKind.Redirected && response.Headers.Location is Uri location
            ? new Uri(_folderUri, location).GetLeftPart(UriPartial.Path)
            : $"HTTP {status}";
        return new WebDavException(kind, message);
    }



    #endregion


}



/// <summary>
/// WebDAV 文件夹里的一个文件。
/// </summary>
/// <param name="Name">文件名。</param>
/// <param name="Size">大小（字节），服务器没给时为 null。</param>
internal sealed record WebDavFile(string Name, long? Size);



/// <summary>
/// WebDAV 操作失败的原因。
/// </summary>
internal enum WebDavErrorKind
{
    /// <summary>其他失败，具体见异常信息。</summary>
    Failed,

    /// <summary>账号或密码不对。</summary>
    Unauthorized,

    /// <summary>没有权限。</summary>
    Forbidden,

    /// <summary>服务器上没有这个地址或文件。</summary>
    NotFound,

    /// <summary>请求太频繁，或服务暂时不可用。</summary>
    TooManyRequests,

    /// <summary>空间不足，或文件超出大小限制。</summary>
    StorageFull,

    /// <summary>对方不是 WebDAV 服务。</summary>
    NotWebDav,

    /// <summary>服务器要求跳转到别的地址，异常信息里是那个地址。</summary>
    Redirected,

    /// <summary>HTTPS 握手失败，多为证书不受信任。</summary>
    SecureConnection,

    /// <summary>连不上服务器。</summary>
    ConnectFailed,

    /// <summary>超时。</summary>
    Timeout,
}



internal sealed class WebDavException : Exception
{

    public WebDavErrorKind Kind { get; }


    public WebDavException(WebDavErrorKind kind, string? message = null, Exception? innerException = null) : base(message ?? kind.ToString(), innerException)
    {
        Kind = kind;
    }

}
