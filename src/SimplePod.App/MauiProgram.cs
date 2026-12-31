using Microsoft.Extensions.Logging;
using SimplePod.App.Pages;
using SimplePod.Core.Library;
using SimplePod.Core.Storage;

namespace SimplePod.App;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

		builder.Services.AddSingleton(_ => new PodcastStore(Path.Combine(FileSystem.AppDataDirectory, "library.db")));
		builder.Services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(60) });
		builder.Services.AddSingleton<PodcastLibrary>();
		builder.Services.AddTransient<LibraryPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
