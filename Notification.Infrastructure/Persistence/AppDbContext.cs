using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Notification.Domain.Entities;

namespace Notification.Infrastructure.Persistence
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options)
            : base(options)
        {
        }

        public DbSet<User> Users { get; set; }

        public DbSet<Notification.Domain.Entities.Notification> Notifications { get; set; }

        public DbSet<NotificationDelivery> NotificationDeliveries { get; set; }
    }
}
