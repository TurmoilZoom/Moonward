using System;

namespace Starward.Features.GameLauncher;

/// <summary>
/// 正在从局域网接收这个游戏，或上次没有收完，此时的文件新旧混在一起，不能直接启动。
/// 属于可预期的情况，调用方据此提示用户即可，不必按故障记录堆栈。
/// </summary>
internal sealed class GameFilesIncompleteException : Exception
{

    /// <summary>正在接收；为 <see langword="false"/> 时是上次没有收完。</summary>
    public bool IsReceiving { get; }


    /// <param name="isReceiving">是否正在接收。</param>
    /// <param name="installPath">游戏目录，只用于日志。</param>
    public GameFilesIncompleteException(bool isReceiving, string? installPath) : base($"Game files are {(isReceiving ? "being received" : "incomplete")}: {installPath}")
    {
        IsReceiving = isReceiving;
    }

}
