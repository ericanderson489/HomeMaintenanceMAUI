using Microsoft.Extensions.Logging;
using HomeMaintenanceMAUI.Services;
#if WINDOWS
using HomeMaintenanceMAUI.Platforms.Windows;
#endif
// This is the main entry point for the .NET MAUI application.
namespace HomeMaintenanceMAUI
{   // The MauiProgram class is responsible for configuring and creating the MAUI application.
    public static class MauiProgram
    {   // The CreateMauiApp method sets up the application, including fonts and logging.
        public static MauiApp CreateMauiApp()
        {   // Create a new MAUI application builder.
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {   // Add custom fonts to the application.
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

#if WINDOWS
            builder.Services.AddSingleton<IStartupAppService, WindowsStartupAppService>();
            // NEW: Scheduling is opt-in; constructing these services registers no Windows task.
            builder.Services.AddSingleton<IBackgroundReminderScheduler,
                WindowsBackgroundReminderScheduler>();
#else
            builder.Services.AddSingleton<IStartupAppService, UnsupportedStartupAppService>();
            builder.Services.AddSingleton<IBackgroundReminderScheduler,
                UnsupportedBackgroundReminderScheduler>();
#endif
            builder.Services.AddSingleton(services => BackgroundReminderService.Create(
                services.GetRequiredService<IBackgroundReminderScheduler>()));

#if DEBUG
    		builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}
