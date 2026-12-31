using Starward.Core.GameRecord;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// HoYoLAB 请求语言：<see cref="HoyolabClient.UseLanguage"/> 只影响当前异步流，不改动共用的 <see cref="HoyolabClient.Language"/>。
/// </summary>
public class HoyolabClientLanguageTests
{

    private static readonly GameRecordRole Role = new() { Uid = 1012345678, GameBiz = "nap_global", Region = "prod_gf_us", Cookie = "ltuid_v2=1" };


    [Fact]
    public async Task UseLanguage_ChangesRequestHeader_AndRestoresAfterDispose()
    {
        var handler = new LanguageHandler();
        var client = new HoyolabClient(new HttpClient(handler));

        using (client.UseLanguage("zh-CN"))
        {
            await client.GetZZZActivityCalendarAsync(Role);
        }
        Assert.Equal("zh-cn", handler.LastLanguage);

        // 没有设置过语言时默认英文
        await client.GetZZZActivityCalendarAsync(Role);
        Assert.Equal("en-us", handler.LastLanguage);
    }


    [Fact]
    public async Task UseLanguage_DoesNotAffectOtherFlows_AndIgnoresTheirChanges()
    {
        var client = new HoyolabClient(new HttpClient(new LanguageHandler())) { Language = "ja-jp" };
        var entered = new TaskCompletionSource();
        var changed = new TaskCompletionSource();

        Task<string> scoped = Task.Run(async () =>
        {
            using var _ = client.UseLanguage("zh-CN");
            entered.SetResult();
            await changed.Task;
            return client.Language;
        });
        await entered.Task;
        Assert.Equal("ja-jp", client.Language);
        client.Language = "ko-kr";
        changed.SetResult();

        Assert.Equal("zh-cn", await scoped);
        Assert.Equal("ko-kr", client.Language);
    }


    /// <summary>记下请求头里的语言，返回空的成功响应。</summary>
    private sealed class LanguageHandler : HttpMessageHandler
    {
        public string? LastLanguage { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastLanguage = Assert.Single(request.Headers.GetValues("X-Rpc-Language").SelectMany(x => x.Split(',')).Select(x => x.Trim()).Distinct());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"retcode":0,"message":"OK","data":{}}""", Encoding.UTF8, "application/json"),
            });
        }
    }

}
