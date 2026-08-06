using Notification.Domain.Entities;

namespace Notification.Infrastructure.Persistence
{
    public static class DbInitializer
    {
        public static void Seed(AppDbContext context)
        {
            if (context.Users.Any())
            {
                return;
            }

            var users = new List<User>
            {
                new User { Name = "Anna", Email = "anna@example.com" },
                new User { Name = "Aram", Email = "aram@example.com" },
                new User { Name = "Lilit", Email = "lilit@example.com" },
                new User { Name = "David", Email = "david@example.com" },
                new User { Name = "Emma", Email = "emma@example.com" }
            };

            context.Users.AddRange(users);
            context.SaveChanges();
        }
    }
}