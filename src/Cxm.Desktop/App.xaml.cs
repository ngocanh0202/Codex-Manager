namespace Cxm.Desktop;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new MainPage()) { Title = "Codex Manager", Width = 1280, Height = 800, MinimumWidth = 720, MinimumHeight = 480 };
	}
}
