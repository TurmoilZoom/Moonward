namespace Starward.Features.ComputerInfo;

/// <summary>
/// 电脑配置里的一项硬件，例如一块显卡、一个显示器。
/// </summary>
public sealed partial class ComputerInfoItem
{

    /// <summary>
    /// 名称，如 <c>NVIDIA GeForce RTX 5060 Ti</c>
    /// </summary>
    public string Name { get; set; } = "";


    /// <summary>
    /// 补充说明，如显存与驱动版本；没有时为空字符串
    /// </summary>
    public string Detail { get; set; } = "";


    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);


    /// <summary>
    /// 这一项里有可以在 Windows 设置里更改的内容，所在卡片据此显示跳转按钮
    /// </summary>
    public bool IsConfigurable { get; set; }

}
