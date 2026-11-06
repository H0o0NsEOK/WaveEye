namespace WaveEye;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var navigationPage = new NavigationPage(new WelcomePage())
        {
            BarBackgroundColor = Color.FromArgb("#F5FAFA"),
            BarTextColor = Color.FromArgb("#163B46")
        };

        return new Window(navigationPage);
    }
}
