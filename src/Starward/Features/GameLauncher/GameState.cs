namespace Starward.Features.GameLauncher;

public enum GameState
{

    None = 0,


    StartGame = 1,


    GameIsRunning = 2,


    InstallGame = 3,


    UpdateGame = 4,


    UpdatePlugin = 5,


    Installing = 6,


    ResumeDownload = 7,


    ComingSoon = 8,


    /// <summary>
    /// 自定义游戏登记的 exe 不见了（被删或移动），按钮用来重新选择 exe
    /// </summary>
    LocateGame = 9,

}