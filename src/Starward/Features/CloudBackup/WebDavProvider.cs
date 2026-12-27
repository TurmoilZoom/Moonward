using System;
using System.Collections.Generic;

namespace Starward.Features.CloudBackup;

/// <summary>
/// 常见的 WebDAV 服务，用来在设置里直接填入地址。
/// </summary>
/// <param name="Id">标识，决定显示的名称。</param>
/// <param name="Address">服务器地址；自己搭的服务是模板，里面大写的部分要用户改掉。</param>
internal sealed record WebDavProvider(string Id, string Address)
{

    public const string Nutstore = nameof(Nutstore);
    public const string Pan123 = nameof(Pan123);
    public const string Koofr = nameof(Koofr);
    public const string YandexDisk = nameof(YandexDisk);
    public const string Nextcloud = nameof(Nextcloud);
    public const string Synology = nameof(Synology);


    /// <summary>模板里代替服务器地址的部分。</summary>
    public const string HostPlaceholder = "YOUR-SERVER";

    /// <summary>模板里代替账号的部分。</summary>
    private const string UserPlaceholder = "USERNAME";


    /// <summary>
    /// 全部服务。前面是地址固定的网盘，后面是自己搭的服务。
    /// </summary>
    public static IReadOnlyList<WebDavProvider> All { get; } =
    [
        new(Nutstore, "https://dav.jianguoyun.com/dav/"),
        new(Pan123, "https://webdav.123pan.cn/webdav/"),
        new(Koofr, "https://app.koofr.net/dav/Koofr/"),
        new(YandexDisk, "https://webdav.yandex.ru/"),
        new(Nextcloud, $"https://{HostPlaceholder}/remote.php/dav/files/{UserPlaceholder}/"),
        new(Synology, $"https://{HostPlaceholder}:5006/"),
    ];


    /// <summary>是否为要用户自己改的模板。</summary>
    public bool IsTemplate => HasPlaceholder(Address);


    /// <summary>
    /// 地址里是否还有没改掉的模板内容。区分大小写：解析后的主机名会变成小写，要用原文判断。
    /// </summary>
    /// <param name="address">用户填写的地址。</param>
    public static bool HasPlaceholder(string? address)
    {
        return address is not null
            && (address.Contains(HostPlaceholder, StringComparison.Ordinal) || address.Contains($"/{UserPlaceholder}/", StringComparison.Ordinal));
    }

}
