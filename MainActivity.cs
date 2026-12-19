using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;

namespace Lumenfall;

[Activity(Label = "LUMENFALL", MainLauncher = true,
    Icon = "@drawable/ic_launcher", RoundIcon = "@drawable/ic_launcher",
    Theme = "@android:style/Theme.NoTitleBar.Fullscreen",
    ScreenOrientation = ScreenOrientation.Landscape,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden)]
public class MainActivity : Activity
{
    private GameView? gameView;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        RequestWindowFeature(WindowFeatures.NoTitle);
        Window?.SetFlags(WindowManagerFlags.Fullscreen, WindowManagerFlags.Fullscreen);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        HideSystemUi();
        gameView = new GameView(this);
        SetContentView(gameView);
    }

    private void HideSystemUi()
    {
        if (Window?.DecorView == null) return;
#pragma warning disable CA1422 // SystemUiVisibility ainda funciona no minSdk 26
        Window.DecorView.SystemUiVisibility =
            (StatusBarVisibility)(SystemUiFlags.Fullscreen
                | SystemUiFlags.HideNavigation
                | SystemUiFlags.ImmersiveSticky
                | SystemUiFlags.LayoutFullscreen
                | SystemUiFlags.LayoutHideNavigation
                | SystemUiFlags.LayoutStable);
#pragma warning restore CA1422
    }

    protected override void OnResume()
    {
        base.OnResume();
        HideSystemUi();
        gameView?.ResumeGame();
    }

    protected override void OnPause()
    {
        gameView?.PauseGame();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        gameView?.ReleaseAudio();
        base.OnDestroy();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) HideSystemUi();
    }
}
