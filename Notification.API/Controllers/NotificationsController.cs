using Microsoft.AspNetCore.Mvc;
using Notification.Application.DTOs;
using Notification.Application.Services;

namespace Notification.API.Controllers
{
    [ApiController]
    [Route("notifications")]
    public class NotificationsController : ControllerBase
    {
        private readonly NotificationService _service;

        public NotificationsController(NotificationService service)
        {
            _service = service;
        }

        [HttpGet]
        public IActionResult GetAll()
        {
            var notifications = _service.GetAll();

            return Ok(notifications);
        }

        [HttpGet("{id}")]
        public IActionResult GetById(int id)
        {
            var notification = _service.GetById(id);

            if (notification == null)
            {
                return NotFound();
            }

            return Ok(notification);
        }

        [HttpPost]
        public IActionResult Create(CreateNotificationDto dto)
        {
            _service.Create(dto);

            return Ok("Notification created successfully.");
        }

        [HttpPost("{id}/cancel")]
        public IActionResult Cancel(int id)
        {
            var result = _service.Cancel(id);

            if (!result)
            {
                return BadRequest("Notification cannot be cancelled.");
            }

            return Ok("Notification cancelled successfully.");
        }
    }
}