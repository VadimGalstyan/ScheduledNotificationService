using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Notification.Application.DTOs
{
    public class NotificationDeliveryDto
    {
        public int UserId { get; set; }

        public string Status { get; set; } = string.Empty;

        public int AttemptCount { get; set; }

        public DateTime? SentAt { get; set; }

        public string? LastError { get; set; }
    }
}
