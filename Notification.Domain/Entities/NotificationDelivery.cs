using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Notification.Domain.Entities
{
    public class NotificationDelivery
    {
        public int Id { get; set; }

        public int NotificationId { get; set; }

        public int UserId { get; set; }

        public string Status { get; set; } = "Pending";

        public int AttemptCount { get; set; }

        public DateTime? SentAt { get; set; }

        public string? LastError { get; set; }

        public Notification? Notification { get; set; }

        public User? User { get; set; }
    }
}
