using Microsoft.EntityFrameworkCore;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;

namespace Notification.Worker.Services;

public class NotificationWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<NotificationWorker> _logger;

    public NotificationWorker(IServiceProvider serviceProvider,ILogger<NotificationWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await ProcessNotifications();

            await Task.Delay(10000, stoppingToken);
        }
    }

    private async Task ProcessNotifications()
    {
        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var notificationIds = await context.Notifications.Where(x => x.Status == "Pending" && x.ScheduledAt <= DateTime.UtcNow)
            .Select(x => x.Id).ToListAsync();

        var users = await context.Users.ToListAsync();

        foreach (var id in notificationIds)
        {
            var claimed = await context.Notifications
                .Where(x => x.Id == id && x.Status == "Pending")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Processing"));

            if (claimed == 0)
            {
                continue;
            }

            var notification = await context.Notifications.FirstAsync(x => x.Id == id);
            await ProcessNotification(context, users, notification);
        }
    }

    private async Task CreateDeliveries(AppDbContext context,List<User> users,Notification.Domain.Entities.Notification notification)
    {
        foreach (var user in users)
        {
            bool exists = await context.NotificationDeliveries.AnyAsync(x =>
                x.NotificationId == notification.Id &&
                x.UserId == user.Id);

            if (!exists)
            {
                context.NotificationDeliveries.Add(new NotificationDelivery
                {
                    NotificationId = notification.Id,
                    UserId = user.Id,
                    Status = "Pending",
                    AttemptCount = 0
                });
            }
        }

        await context.SaveChangesAsync();
    }


    private async Task SendDeliveries(AppDbContext context,Notification.Domain.Entities.Notification notification)
    {
        var deliveries = await context.NotificationDeliveries
            .Where(x => x.NotificationId == notification.Id &&
                        (x.Status == "Pending" || x.Status == "Failed") && x.AttemptCount < 3).ToListAsync();

        var random = new Random();

        foreach (var delivery in deliveries)
        {
            delivery.AttemptCount++;

            bool success = random.Next(1, 101) > 10;

            if (success)
            {
                delivery.Status = "Sent";
                delivery.SentAt = DateTime.Now;
                delivery.LastError = null;

                _logger.LogInformation("Notification sent to user {UserId}.",delivery.UserId);
            }
            else
            {
                delivery.LastError = "Simulated failure";

                if (delivery.AttemptCount >= 3)
                {
                    delivery.Status = "MaxRetryReached";
                }
                else
                {
                    delivery.Status = "Failed";
                }

                _logger.LogWarning("Notification failed for user {UserId}. Attempt {Attempt}.",delivery.UserId,delivery.AttemptCount);
            }
        }

        await context.SaveChangesAsync();
    }

    private async Task UpdateNotificationStatus(AppDbContext context,Notification.Domain.Entities.Notification notification)
    {
        var deliveries = await context.NotificationDeliveries
            .Where(x => x.NotificationId == notification.Id).ToListAsync();

        if (deliveries.All(x => x.Status == "Sent"))
        {
            notification.Status = "Completed";
        }
        else if (deliveries.Any(x => x.Status == "Failed" && x.AttemptCount < 3))
        {
            notification.Status = "Pending";
        }
        else
        {
            notification.Status = "CompletedWithErrors";
        }

        await context.SaveChangesAsync();
    }
    private async Task ProcessNotification(AppDbContext context,List<User> users,Notification.Domain.Entities.Notification notification)
    {
        notification.Status = "Processing";
        await context.SaveChangesAsync();

        await CreateDeliveries(context, users, notification);

        await SendDeliveries(context, notification);

        await UpdateNotificationStatus(context, notification);

        _logger.LogInformation("Notification {NotificationId} processed.",notification.Id);
    }
}