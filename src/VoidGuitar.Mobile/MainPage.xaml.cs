using Microsoft.AspNetCore.Components.WebView;

namespace VoidGuitar.Mobile;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
#if ANDROID
        blazorWebView.BlazorWebViewInitialized += OnBlazorWebViewInitialized;
#endif
    }

#if ANDROID
    private static void OnBlazorWebViewInitialized(object? sender, BlazorWebViewInitializedEventArgs e)
    {
        // Allow AlphaTab offline WebAudio AudioContext playback without requiring a second DOM gesture.
        if (e.WebView?.Settings is { } settings)
        {
            settings.MediaPlaybackRequiresUserGesture = false;
        }
    }
#endif
}
