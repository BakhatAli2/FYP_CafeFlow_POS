#if ANDROID
using Android.Net.Http;
using Android.Webkit;
using Microsoft.Maui.Handlers;
#endif

namespace CafeFlow.Mobile;

public partial class MainPage : ContentPage
{
    private const string ServerUrlKey = "CafeFlowServerUrl";
    private const string DevCertKey = "CafeFlowAllowDevCert";
    private const string DefaultUrl = "http://10.0.2.2:5142";

    public MainPage()
    {
        InitializeComponent();
        var saved = Preferences.Default.Get(ServerUrlKey, DefaultUrl);
        var devCert = Preferences.Default.Get(DevCertKey, false);
        UrlEntry.Text = saved;
        DevCertCheck.IsChecked = devCert;
        ConfigureWebViewHandler();
        LoadServer(saved);
    }

    private void ConfigureWebViewHandler()
    {
#if ANDROID
        WebViewHandler.Mapper.AppendToMapping("CafeFlowAndroid", (handler, view) =>
        {
            var webView = handler.PlatformView;
            webView.Settings.JavaScriptEnabled = true;
            webView.Settings.DomStorageEnabled = true;
            webView.Settings.DatabaseEnabled = true;
            CookieManager.Instance?.SetAcceptCookie(true);
            CookieManager.Instance?.SetAcceptThirdPartyCookies(webView, true);
            if (handler is WebViewHandler mauiHandler)
                webView.SetWebViewClient(new CafeFlowWebViewClient(mauiHandler, () => Preferences.Default.Get(DevCertKey, false)));
        });
#endif
    }

    private void LoadServer(string rawUrl)
    {
        OfflineBanner.IsVisible = false;
        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ErrorDetails.Text = "Enter a valid http:// or https:// server URL.";
            OfflineBanner.IsVisible = true;
            return;
        }
        PortalWebView.Source = uri.ToString();
    }

    private void OnBackClicked(object? sender, EventArgs e)
    {
        if (PortalWebView.CanGoBack) PortalWebView.GoBack();
    }

    private void OnReloadClicked(object? sender, EventArgs e)
    {
        OfflineBanner.IsVisible = false;
        PortalWebView.Reload();
    }

    private void OnHomeClicked(object? sender, EventArgs e) =>
        LoadServer(Preferences.Default.Get(ServerUrlKey, DefaultUrl));

    private void OnToggleSettingsClicked(object? sender, EventArgs e) =>
        SettingsPanel.IsVisible = !SettingsPanel.IsVisible;

    private void OnSaveUrlClicked(object? sender, EventArgs e)
    {
        var url = (UrlEntry.Text ?? "").Trim().TrimEnd('/');
        Preferences.Default.Set(ServerUrlKey, url);
        Preferences.Default.Set(DevCertKey, DevCertCheck.IsChecked);
        SettingsPanel.IsVisible = false;
        LoadServer(url);
    }

    private void OnNavigating(object? sender, WebNavigatingEventArgs e) => OfflineBanner.IsVisible = false;

    private void OnNavigated(object? sender, WebNavigatedEventArgs e)
    {
        if (e.Result != WebNavigationResult.Success)
        {
            ErrorDetails.Text = $"Unable to load {e.Url} ({e.Result}). Ensure your phone and PC are on the same Wi-Fi and CafeFlow is running.";
            OfflineBanner.IsVisible = true;
        }
    }

    protected override bool OnBackButtonPressed()
    {
        if (PortalWebView.CanGoBack)
        {
            PortalWebView.GoBack();
            return true;
        }
        return base.OnBackButtonPressed();
    }

#if ANDROID
    private sealed class CafeFlowWebViewClient(WebViewHandler handler, Func<bool> allowDevCert)
        : Microsoft.Maui.Platform.MauiWebViewClient(handler)
    {
        public override void OnReceivedSslError(Android.Webkit.WebView? view, SslErrorHandler? sslHandler, SslError? error)
        {
            if (allowDevCert()) sslHandler?.Proceed();
            else base.OnReceivedSslError(view, sslHandler, error);
        }
    }
#endif
}
