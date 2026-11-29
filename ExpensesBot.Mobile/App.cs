using Microsoft.AspNetCore.Components.WebView.Maui;

namespace ExpensesBot.Mobile;

/// <summary>One window, one page: a web view with the shared Blazor screens.</summary>
public sealed class App : Application
{
    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new ContentPage
        {
            Content = new BlazorWebView
            {
                HostPage = "wwwroot/index.html",
                RootComponents = { new RootComponent { Selector = "#app", ComponentType = typeof(Components.MobileRoot) } }
            }
        })
        { Title = "ExpensesBot" };
}
