using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Starward.Features.LanTransfer;


/// <summary>
/// 局域网传输的约定：上限与操作名，端口见 <see cref="LanTransferChannel"/>。
/// </summary>
/// <remarks>
/// <para>
/// 与 <see cref="LanSync"/>（只合并记录）相互独立，端口和魔数都不同，两者可以同时共享。
/// 连接全程走 TLS，帧格式沿用 <see cref="LanSync.LanSyncFrame"/>。
/// </para>
/// <para>
/// 一条连接：接收端 <see cref="OperationHello"/> → 发送端回复盐和随机数 → 接收端 <see cref="OperationAuth"/> 证明自己知道验证码
/// → 发送端也回一份证明 → 之后可以重复发送其余操作。每条连接同一时间只处理一个请求，并行靠多条连接。
/// </para>
/// <para>
/// 发送端没有要求输入验证码时，在 <see cref="OperationHello"/> 的回复里直接给出（<see cref="LanTransferResponse.Code"/>），其余步骤不变。
/// 旧版本不认识这个字段，仍由用户输入，同样能连接。
/// </para>
/// </remarks>
internal static class LanTransferProtocol
{

    /// <summary>
    /// 本机支持的最高协议版本。两端各报自己支持的范围，使用都支持的最高版本，见 <see cref="Negotiate"/>。
    /// </summary>
    /// <remarks>
    /// 只增加可选的字段时不用改：不认识的字段会被忽略。增加操作或改变含义时加一，
    /// 并按 <see cref="LanTransferSession.Protocol"/> 判断对方能不能用；放弃兼容旧版本时才提高 <see cref="MinVersion"/>。
    /// </remarks>
    public const int Version = 1;

    /// <summary>本机还支持的最低协议版本。</summary>
    public const int MinVersion = 1;

    /// <summary>发现报文里的魔数。</summary>
    public const string Magic = "MWLT";

    /// <summary>发现报文上限。</summary>
    public const int MaxDiscoveryLength = 4 << 10;

    /// <summary>验证码位数。</summary>
    public const int CodeLength = 6;

    /// <summary>同一地址最多错几次验证码，达到后不再理会这个地址。</summary>
    public const int MaxFailedAttemptsPerAddress = 5;

    /// <summary>所有地址合计最多错几次，达到后不再接受新的设备。</summary>
    public const int MaxFailedAttempts = 20;

    /// <summary>
    /// 由验证码派生密钥的迭代次数。验证码只有 6 位，靠慢哈希拖慢离线穷举；两端每次共享只算一次。
    /// </summary>
    public const int KeyIterations = 200_000;

    /// <summary>盐、随机数与派生密钥的长度。</summary>
    public const int NonceLength = 32;

    /// <summary>文件内容校验值（SHA-256）的长度。</summary>
    public const int HashLength = 32;

    /// <summary>TLS 握手用的主机名，只是占位，身份靠验证码证明。</summary>
    public const string CertificateHostName = "moonward.local";

    /// <summary>读写文件和网络的缓冲区大小。</summary>
    public const int BufferSize = 1 << 20;

    /// <summary>请求帧上限，最长的字段是文件相对路径。</summary>
    public const int MaxRequestLength = 256 << 10;

    /// <summary>普通响应帧上限。</summary>
    public const int MaxResponseLength = 4 << 20;

    /// <summary>文件列表帧上限，约可容纳一百万个文件。</summary>
    public const int MaxFileListLength = 256 << 20;

    /// <summary>取对方设备名、盐和随机数，不需要验证码。</summary>
    public const string OperationHello = "hello";

    /// <summary>证明自己知道验证码。</summary>
    public const string OperationAuth = "auth";

    /// <summary>取对方正在共享的内容。</summary>
    public const string OperationItems = "items";

    /// <summary>取一项内容的文件列表，响应帧之后紧跟一个 <see cref="LanTransferFileList"/> 帧。</summary>
    public const string OperationFiles = "files";

    /// <summary>取一个文件的校验值，用于判断大小相同、修改时间不同的文件是否一致。</summary>
    public const string OperationHash = "hash";

    /// <summary>
    /// 取一个文件的内容，响应帧之后紧跟 <see cref="LanTransferResponse.Length"/> 字节内容，
    /// 再跟 <see cref="HashLength"/> 字节整个文件的校验值。续传时对方要先读一遍前面的部分，读完再发一个响应帧，然后才是内容。
    /// </summary>
    public const string OperationGet = "get";

    /// <summary>告诉对方开始接收，附带总字节数和要接收的项目，用于对方显示进度，以及更新游戏前判断是否会中断发送。</summary>
    public const string OperationBegin = "begin";

    /// <summary>告诉对方已全部收完，只用于对方显示进度。</summary>
    public const string OperationEnd = "end";


    /// <summary>
    /// 选出两端都支持的最高协议版本。
    /// </summary>
    /// <param name="version">一端支持的最高版本。</param>
    /// <param name="minVersion">一端支持的最低版本。</param>
    /// <param name="peerVersion">另一端支持的最高版本。</param>
    /// <param name="peerMinVersion">另一端支持的最低版本。</param>
    /// <returns>使用的版本，没有共同支持的版本时为 <see langword="null"/>。</returns>
    public static int? Negotiate(int version, int minVersion, int peerVersion, int peerMinVersion)
    {
        int result = Math.Min(version, peerVersion);
        return result >= Math.Max(minVersion, peerMinVersion) ? result : null;
    }

}



/// <summary>
/// 发现报文。接收端广播时只填 <see cref="Magic"/>，发送端回复全部字段。
/// </summary>
internal sealed class LanTransferDiscoveryMessage
{

    public string? Magic { get; set; }

    /// <summary>一次共享的标识，接收端据此认出从不同网络搜到的同一台设备。</summary>
    public string? ShareId { get; set; }

    public string? DeviceName { get; set; }

    /// <summary>发送端实际监听的 TCP 端口。</summary>
    public int Port { get; set; }

    public string? AppVersion { get; set; }

    /// <summary>不用输入验证码就能连接。旧版本没有这个字段，都要输入。</summary>
    public bool IsOpen { get; set; }

}



/// <summary>
/// 接收端发给发送端的请求。
/// </summary>
internal sealed class LanTransferRequest
{

    /// <summary>支持的最高协议版本，只在 <see cref="LanTransferProtocol.OperationHello"/> 里填写。</summary>
    public int Protocol { get; set; }

    /// <summary>支持的最低协议版本，只在 <see cref="LanTransferProtocol.OperationHello"/> 里填写。</summary>
    public int MinProtocol { get; set; }

    public string? Operation { get; set; }

    public string? DeviceName { get; set; }

    /// <summary>接收端一次会话的标识，发送端据此把同一台设备的多条连接算在一起。</summary>
    public string? ClientId { get; set; }

    public byte[]? Nonce { get; set; }

    public byte[]? Proof { get; set; }

    public string? ItemId { get; set; }

    /// <summary>要接收的项目，按接收的顺序排列，只在 <see cref="LanTransferProtocol.OperationBegin"/> 里填写。</summary>
    public List<string>? ItemIds { get; set; }

    /// <summary>取文件列表时得到的 <see cref="LanTransferResponse.Revision"/>，对不上时返回 <see cref="LanTransferErrorCodes.ItemBusy"/>。</summary>
    public int Revision { get; set; }

    /// <summary>文件在该项内容里的相对路径，与文件列表里的写法完全一致。</summary>
    public string? Path { get; set; }

    /// <summary>从哪里开始取，用于断点续传。</summary>
    public long Offset { get; set; }

    /// <summary>文件大小，与对方磁盘上的对不上时返回 <see cref="LanTransferErrorCodes.Changed"/>。</summary>
    public long Size { get; set; }

    /// <summary>文件修改时间（UTC ticks），作用同 <see cref="Size"/>。</summary>
    public long ModifiedTime { get; set; }

    public long TotalBytes { get; set; }

}



/// <summary>
/// 发送端的响应。
/// </summary>
internal sealed class LanTransferResponse
{

    public bool Ok { get; set; }

    /// <summary>失败原因，取值见 <see cref="LanTransferErrorCodes"/>。</summary>
    public string? Error { get; set; }

    /// <summary>对方还在读磁盘，不是真正的响应，继续等下一个。</summary>
    public bool IsPending { get; set; }

    /// <summary>这条连接使用的协议版本，只在回复 <see cref="LanTransferProtocol.OperationHello"/> 时填写。</summary>
    public int Protocol { get; set; }

    public string? DeviceName { get; set; }

    public string? AppVersion { get; set; }

    public byte[]? Salt { get; set; }

    /// <summary>验证码，只在回复 <see cref="LanTransferProtocol.OperationHello"/> 时填写；要由用户输入时为 <see langword="null"/>。</summary>
    public string? Code { get; set; }

    public byte[]? Nonce { get; set; }

    public byte[]? Proof { get; set; }

    /// <summary>共享的内容里有放在机械硬盘上的，接收端据此减少并行数。</summary>
    public bool IsRotational { get; set; }

    public List<LanTransferItemInfo>? Items { get; set; }

    /// <summary>文件列表的编号，之后比对和取文件时要带上，见 <see cref="LanTransferShareItem.Revision"/>。</summary>
    public int Revision { get; set; }

    public long Length { get; set; }

    public byte[]? Hash { get; set; }

    /// <summary>文件已变化时，对方磁盘上的实际大小和修改时间。</summary>
    public long Size { get; set; }

    public long ModifiedTime { get; set; }

}



/// <summary>
/// 共享内容的种类。
/// </summary>
internal enum LanTransferItemKind
{
    File = 0,

    Folder = 1,

    /// <summary>已安装的游戏，传完后登记为接收端的安装位置。</summary>
    Game = 2,
}



/// <summary>
/// 对方正在共享的一项内容。
/// </summary>
internal sealed class LanTransferItemInfo
{

    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public LanTransferItemKind Kind { get; set; }

    public string? GameBiz { get; set; }

    public string? GameVersion { get; set; }

    /// <summary>崩坏3国际服同一 <see cref="GameBiz"/> 下还分几个区服，用它区分。</summary>
    public string? GameId { get; set; }

    /// <summary>总大小，对方还没统计完时为 <see langword="null"/>。</summary>
    public long? TotalBytes { get; set; }

}



internal sealed class LanTransferFileList
{

    public List<LanTransferFile> Files { get; set; } = [];

    /// <summary>发送端因没有权限等原因读不到、没有列入的文件和文件夹数。</summary>
    public int InaccessibleCount { get; set; }

}



internal sealed class LanTransferFile
{

    /// <summary>相对路径，以 <c>/</c> 分隔。</summary>
    public string Path { get; set; } = "";

    public long Size { get; set; }

    /// <summary>修改时间（UTC ticks）。</summary>
    public long ModifiedTime { get; set; }

    /// <summary>空文件夹，非空的文件夹不单独列出。</summary>
    public bool IsFolder { get; set; }

    /// <summary>
    /// 游戏文件的标识。对方的几个区服通过硬链接共用一个文件时，它们的标识相同，只需要传一份。
    /// 只在同一次共享里有意义，磁盘不支持时为 <see langword="null"/>。
    /// </summary>
    public string? LinkId { get; set; }

}



/// <summary>
/// 响应里的错误码。只在两端之间传递，界面文案由接收端映射。
/// </summary>
internal static class LanTransferErrorCodes
{

    public const string ProtocolMismatch = "protocol_mismatch";

    public const string InvalidCode = "invalid_code";

    public const string Locked = "locked";

    /// <summary>对方单独断开了这台设备。</summary>
    public const string Removed = "removed";

    public const string BadRequest = "bad_request";

    /// <summary>这项内容或文件已不再共享。</summary>
    public const string NotFound = "not_found";

    /// <summary>对方正在改动这项内容，或在取得文件列表之后改动过，要等对方完成后重新接收。</summary>
    public const string ItemBusy = "item_busy";

    /// <summary>文件的大小或修改时间与请求里的不同。</summary>
    public const string Changed = "changed";

    /// <summary>文件被占用或没有权限读取。</summary>
    public const string Unreadable = "unreadable";

    public const string Internal = "internal";

}



[JsonSerializable(typeof(LanTransferDiscoveryMessage))]
[JsonSerializable(typeof(LanTransferRequest))]
[JsonSerializable(typeof(LanTransferResponse))]
[JsonSerializable(typeof(LanTransferFileList))]
internal partial class LanTransferJsonContext : JsonSerializerContext;



/// <summary>
/// 局域网传输失败的类型，界面据此选择提示文案。
/// </summary>
internal enum LanTransferErrorKind
{
    /// <summary>手动输入的地址无法解析。</summary>
    InvalidAddress,

    /// <summary>连不上对方，或连接超时。</summary>
    ConnectFailed,

    /// <summary>对方要求输入验证码。</summary>
    CodeRequired,

    InvalidCode,

    /// <summary>对方停止后又重新开始了共享，要重新连接。</summary>
    Restarted,

    /// <summary>对方因验证码错误次数过多，不再接受本机。</summary>
    Locked,

    /// <summary>对方单独断开了本机，要用新的验证码重新连接。</summary>
    Removed,

    ProtocolMismatch,

    /// <summary>连接中断，多次重连后仍不成功。</summary>
    Disconnected,

    /// <summary>内容或文件已不再共享。</summary>
    NotFound,

    /// <summary>对方正在更新、修复或卸载这个游戏，只影响这一项内容。</summary>
    ItemBusy,

    /// <summary>对方的文件在传输过程中变化。</summary>
    Changed,

    /// <summary>收到的内容与校验值不符。</summary>
    HashMismatch,

    DiskFull,

    /// <summary>没有写入目标文件夹的权限。</summary>
    AccessDenied,

    /// <summary>已经在往这个文件夹接收，可能是另一个 Moonward 进程。</summary>
    TargetBusy,

    Failed,
}



/// <summary>
/// 局域网传输的可预期失败。
/// </summary>
internal sealed class LanTransferException : Exception
{

    public LanTransferErrorKind Kind { get; }

    /// <summary><see cref="LanTransferErrorKind.DiskFull"/> 时需要的空间。</summary>
    public long RequiredBytes { get; init; }

    /// <summary><see cref="LanTransferErrorKind.DiskFull"/> 时可用的空间。</summary>
    public long AvailableBytes { get; init; }

    /// <summary><see cref="LanTransferErrorKind.Changed"/> 时对方文件的实际大小。</summary>
    public long ActualSize { get; init; }

    /// <summary><see cref="LanTransferErrorKind.Changed"/> 时对方文件的实际修改时间。</summary>
    public long ActualModifiedTime { get; init; }

    /// <summary>出错的本机路径。</summary>
    public string? LocalPath { get; init; }


    public LanTransferException(LanTransferErrorKind kind, string? message = null, Exception? innerException = null) : base(message ?? kind.ToString(), innerException)
    {
        Kind = kind;
    }

}
