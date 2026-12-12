namespace CafeFlow.Mobile;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new NavigationPage(new MainPage())
        {
            BarBackgroundColor = Color.FromArgb("#090b15"),
            BarTextColor = Color.FromArgb("#f2f1fc")
        });
}
