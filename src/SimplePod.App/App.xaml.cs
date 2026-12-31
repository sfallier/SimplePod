using Microsoft.Extensions.DependencyInjection;
using SimplePod.App.Pages;

namespace SimplePod.App;

public partial class App : Application
{
	private readonly IServiceProvider services;

	public App(IServiceProvider services)
	{
		this.services = services;
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new NavigationPage(services.GetRequiredService<LibraryPage>()));
	}
}