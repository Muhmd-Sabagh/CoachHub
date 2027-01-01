using CoachHub.Application.Auditing;
using CoachHub.Application.Assessments;
using CoachHub.Application.Auth;
using CoachHub.Application.Auth.Sessions;
using CoachHub.Application.Billing;
using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Application.Communications;
using CoachHub.Application.Clients;
using CoachHub.Application.DietPlanning;
using CoachHub.Application.FoodTracking;
using CoachHub.Application.Media;
using CoachHub.Application.Pdf;
using CoachHub.Application.PlanDelivery;
using CoachHub.Application.Nutrition;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.SavedPlans;
using CoachHub.Application.Settings;
using CoachHub.Application.Training;
using CoachHub.Application.WorkoutPlanning;
using CoachHub.Application.Calendar;
using CoachHub.Application.Chat;
using CoachHub.Application.CheckIns;
using CoachHub.Application.Common;
using CoachHub.Application.ClientFiles;
using CoachHub.Application.Common.Events;
using CoachHub.Application.Dashboards;
using CoachHub.Application.FitnessTests;
using CoachHub.Application.Progress;
using CoachHub.Application.WorkoutTracking;
using CoachHub.Infrastructure.Auditing;
using CoachHub.Infrastructure.Assessments;
using CoachHub.Infrastructure.Auth;
using CoachHub.Infrastructure.Auth.Persistence;
using CoachHub.Infrastructure.Billing;
using CoachHub.Infrastructure.Coaches;
using CoachHub.Infrastructure.Communications;
using CoachHub.Infrastructure.Clients;
using CoachHub.Infrastructure.DietPlanning;
using CoachHub.Infrastructure.FoodTracking;
using CoachHub.Infrastructure.Media;
using CoachHub.Infrastructure.Pdf;
using CoachHub.Infrastructure.PlanDelivery;
using CoachHub.Infrastructure.Persistence;
using CoachHub.Infrastructure.Nutrition;
using CoachHub.Infrastructure.ReferenceData;
using CoachHub.Infrastructure.SavedPlans;
using CoachHub.Infrastructure.Security;
using CoachHub.Infrastructure.Settings;
using CoachHub.Infrastructure.Training;
using CoachHub.Infrastructure.WorkoutPlanning;
using CoachHub.Infrastructure.Calendar;
using CoachHub.Infrastructure.Chat;
using CoachHub.Infrastructure.CheckIns;
using CoachHub.Infrastructure.ClientFiles;
using CoachHub.Infrastructure.Dashboards;
using CoachHub.Application.Automations;
using CoachHub.Application.Habits;
using CoachHub.Application.GroupMessages;
using CoachHub.Infrastructure.GroupMessages;
using CoachHub.Infrastructure.Habits;
using CoachHub.Infrastructure.Automations;
using CoachHub.Infrastructure.Notifications;
using CoachHub.Infrastructure.FitnessTests;
using CoachHub.Infrastructure.Progress;
using CoachHub.Infrastructure.WorkoutTracking;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CoachHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string '" + DatabaseOptions.ConnectionStringName + "' is required.");
        }

        services.AddDbContext<CoachHubDbContext>(options =>
            options.UseSqlServer(
                connectionString,
                sqlServer => sqlServer.MigrationsAssembly(typeof(CoachHubDbContext).Assembly.FullName)));

        services.AddSingleton<DatabaseReadiness>();
        services.AddKeyProtection(configuration);
        services
            .AddIdentityCore<User>(options =>
            {
                options.Password.RequiredLength = 12;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireDigit = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.User.RequireUniqueEmail = true;
            })
            .AddRoles<Role>()
            .AddEntityFrameworkStores<CoachHubDbContext>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<InvitationTokenProvider>(InvitationTokenProviderOptions.ProviderName);
        services.Configure<InvitationTokenProviderOptions>(_ => { });

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<AuthExperienceOptions>(configuration.GetSection(AuthExperienceOptions.SectionName));
        services.Configure<CommunicationOptions>(configuration.GetSection(CommunicationOptions.SectionName));
        services.Configure<AdminBootstrapOptions>(
            configuration.GetSection(AdminBootstrapOptions.SectionName));

        services.AddOptions<SessionOptions>()
            .Bind(configuration.GetSection(SessionOptions.SectionName))
            .PostConfigure(options => options.Validate())
            .ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<SessionOptions>>().Value);

        services.AddOptions<BrandingOptions>().Bind(configuration.GetSection(BrandingOptions.SectionName));
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<BrandingOptions>>().Value);
        services.AddScoped<IBrandRepository, BrandRepository>();
        services.AddScoped<ISettingsRepository, SettingsRepository>();

        services.AddScoped<IIdentityGateway, IdentityGateway>();
        services.AddScoped<IUserSessionRepository, UserSessionRepository>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IMyAccountService, MyAccountService>();
        services.AddScoped<InvitationLinks>();
        services.AddScoped<ICoachRepository, CoachRepository>();
        services.AddScoped<Application.CoachPlans.ICoachPlanRepository, CoachPlans.CoachPlanRepository>();
        services.AddScoped<ICoachAdministrationService, CoachAdministrationService>();
        services.AddScoped<IBillingRepository, BillingRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IPlanDeliveryRepository, PlanDeliveryRepository>();
        services.AddScoped<INotificationSender, EmailNotificationSender>();
        services.AddHttpClient<WhatsAppNotificationSender>();
        services.AddScoped<INotificationSender>(provider => provider.GetRequiredService<WhatsAppNotificationSender>());
        services.AddHostedService<NotificationDispatcher>();
        services.AddHostedService<EventNotificationWorker>();
        services.AddHostedService<SubscriptionScheduleWorker>();
        services.AddHostedService<AutomationWorker>();
        services.AddSingleton<GroupMessageSignal>();
        services.AddSingleton<IGroupMessageSignal>(provider => provider.GetRequiredService<GroupMessageSignal>());
        services.AddHostedService<GroupMessageWorker>();
        services.AddSingleton<ITokenIssuer, JwtTokenIssuer>();
        services.AddScoped<AdminBootstrapper>();

        AddMedia(services, configuration);
        services.AddScoped<IAuditQueryRepository, AuditQueryRepository>();
        services.AddScoped(typeof(IReferenceRepository<>), typeof(ReferenceRepository<>));
        services.AddScoped<ISavedPlanQueryRepository, SavedPlanQueryRepository>();
        services.AddScoped<IFoodRepository, FoodRepository>();
        services.AddScoped<IExerciseRepository, ExerciseRepository>();
        services.AddScoped<IWorkoutPlanRepository, WorkoutPlanRepository>();
        services.AddScoped<IClientRepository, ClientRepository>();
        services.AddScoped<ISubscriptionScheduleRepository, SubscriptionScheduleRepository>();
        services.AddScoped<IClientAccounts, ClientAccounts>();
        services.AddScoped<IDietPlanRepository, DietPlanRepository>();
        services.AddScoped<IFoodTrackingRepository, FoodTrackingRepository>();
        services.AddScoped<IWorkoutTrackingRepository, WorkoutTrackingRepository>();
        services.AddScoped<IProgressRepository, ProgressRepository>();
        services.AddScoped<ICheckInRepository, CheckInRepository>();
        services.AddScoped<IFitnessTestRepository, FitnessTestRepository>();
        // P14: domain events, event notifications, chat and shared files. The API replaces the real-time publisher.
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddSingleton<Application.Notifications.IRealtimePublisher, NullRealtimePublisher>();
        services.AddScoped<Application.Notifications.IAppLinks, AppLinks>();
        services.AddScoped<Application.Notifications.IRecipientDirectory, RecipientDirectory>();
        services.AddScoped<Application.Notifications.IInboxRepository, InboxRepository>();
        services.AddScoped<Application.Notifications.IPlanLookup, PlanLookup>();
        services.AddScoped<Application.Notifications.INotificationEventSource, NotificationEventSource>();
        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddScoped<IClientFileRepository, ClientFileRepository>();
        services.AddScoped<ICalendarRepository, CalendarRepository>();
        services.AddScoped<IDashboardRepository, DashboardRepository>();
        // P17: reports (PDF) and data export (CSV).
        services.AddSingleton<Application.Reports.IReportPdfRenderer, Pdf.QuestReportPdfRenderer>();
        services.AddScoped<Application.Exports.IExportRepository, Exports.ExportRepository>();
        services.AddScoped<IFormRepository, FormRepository>();
        return services;
    }

    private static void AddMedia(
        IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(MediaStorageOptions.SectionName)
            .Get<MediaStorageOptions>()
            ?? throw new InvalidOperationException("Media storage configuration is required.");

        var fileSystem = string.Equals(options.Provider, "FileSystem", StringComparison.OrdinalIgnoreCase);
        var s3 = string.Equals(options.Provider, "S3", StringComparison.OrdinalIgnoreCase);
        if (!fileSystem && !s3)
        {
            throw new InvalidOperationException("Media Provider must be FileSystem or S3.");
        }

        if (fileSystem && string.IsNullOrWhiteSpace(options.StorageRoot))
        {
            throw new InvalidOperationException("Media StorageRoot is required.");
        }

        services.AddOptions<MediaStorageOptions>()
            .Bind(configuration.GetSection(MediaStorageOptions.SectionName))
            .Validate(value => fileSystem
                ? !string.IsNullOrWhiteSpace(value.StorageRoot)
                : !string.IsNullOrWhiteSpace(value.BucketName) &&
                  !string.IsNullOrWhiteSpace(value.AccessKey) &&
                  !string.IsNullOrWhiteSpace(value.SecretKey),
                "Selected media provider configuration is incomplete.")
            .ValidateOnStart();
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        services.AddScoped<ITransactionRunner, TransactionRunner>();
        services.AddScoped<ISystemWork, SystemWork>();
        services.AddScoped<IHandoverRepository, HandoverRepository>();
        services.AddScoped<IAutomationRepository, AutomationRepository>();
        services.AddScoped<IHabitRepository, HabitRepository>();
        services.AddScoped<IGroupMessageRepository, GroupMessageRepository>();
        if (fileSystem)
        {
            services.AddSingleton<MediaFolder>();
            services.AddSingleton<MediaSpace>();
            services.AddScoped<IMediaStorage, FileSystemMediaStorage>();
        }
        else
        {
            services.AddScoped<IMediaStorage, S3MediaStorage>();
        }
        services.AddScoped<IMediaRepository, MediaRepository>();
        services.AddScoped<IPlanPdfClientRepository, PlanPdfClientRepository>();
        services.AddSingleton<IPlanPdfRenderer, QuestPlanPdfRenderer>();
    }
}
