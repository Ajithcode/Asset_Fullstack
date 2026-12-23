using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.CalendarEngine;

/// <summary>
/// Shared Platform Services › Calendar Engine. One module with two sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>WorkingCalendar — working hours per weekday in a time zone, date exceptions, the default calendar, and
/// working-time arithmetic for modules and engines: /api/calendar-engine/working-calendars, /api/calendar-engine/working-time</item>
/// <item>HolidayCalendar — holiday lists (one-off, yearly, multi-day, optional) that working calendars take as days off:
/// /api/calendar-engine/holiday-calendars</item>
/// </list>
/// Shared holds numbering, parsing, the schedule arithmetic (<see cref="CalendarSchedule"/>) and <see cref="CalendarService"/>.
/// </summary>
public static class CalendarEngineModule
{
    public const string Name = "Calendar Engine";

    public static IServiceCollection AddCalendarEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<WorkCalendarRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkCalendarRepository>());
        services.AddScoped<HolidayListRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<HolidayListRepository>());
        services.AddScoped<CalendarShiftRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<CalendarShiftRepository>());
        services.AddScoped<CalendarAssignmentRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<CalendarAssignmentRepository>());
        services.AddScoped<CalendarSettingsRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<CalendarSettingsRepository>());

        services.AddSingleton<CalendarNumbers>();
        services.AddScoped<CalendarService>();
        return services;
    }

    public static WebApplication MapCalendarEngineModule(this WebApplication app)
    {
        app.MapWorkingCalendarEndpoints();  // Working Calendar
        app.MapCalendarSetupEndpoints();    // Shift Calendar, Calendar Assignments, Calendar Settings
        app.MapHolidayCalendarEndpoints();  // Holiday Calendar (the lists)
        app.MapHolidayEndpoints();          // Holiday Calendar screen (holiday by holiday)
        return app;
    }
}
