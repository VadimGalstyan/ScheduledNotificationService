using Notification.Application.DTOs;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;
using System;

namespace Notification.Application.Services
{
    public class NotificationService
    {
        private readonly AppDbContext _context;

        public NotificationService(AppDbContext context)
        {
            _context = context;
        }

        public void Create(CreateNotificationDto dto)
        {
            var notification = new Notification.Domain.Entities.Notification
            {
                Title = dto.Title,
                Message = dto.Message,
                ScheduledAt = dto.ScheduledAt,
                Status = "Pending"
            };

            _context.Notifications.Add(notification);
            _context.SaveChanges();
        }

        public List<Notification.Domain.Entities.Notification> GetAll()
        {
            return _context.Notifications.OrderByDescending(n => n.Id).ToList();
        }
    

        public NotificationDetailsDto? GetById(int id)
        {
            var notification = _context.Notifications.FirstOrDefault(x => x.Id == id);

            if (notification == null)
            {
                return null;
            }

            var deliveries = _context.NotificationDeliveries.Where(x => x.NotificationId == id)
                .Select(x => new NotificationDeliveryDto
                {
                    UserId = x.UserId,
                    Status = x.Status,
                    AttemptCount = x.AttemptCount,
                    SentAt = x.SentAt,
                    LastError = x.LastError
                }).ToList();

            return new NotificationDetailsDto
            {
                Id = notification.Id,
                Title = notification.Title,
                Message = notification.Message,
                ScheduledAt = notification.ScheduledAt,
                Status = notification.Status,
                CreatedAt = notification.CreatedAt,
                Deliveries = deliveries
            };
        }

        public bool Cancel(int id)
        {
            var notification = _context.Notifications.FirstOrDefault(x => x.Id == id);

            if (notification == null)
            {
                return false;
            }

            if (notification.Status != "Pending")
            {
                return false;
            }

            notification.Status = "Cancelled";

            _context.SaveChanges();

            return true;
        }
    }
}