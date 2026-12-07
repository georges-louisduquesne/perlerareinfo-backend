using ApiPerleRare.Application.Mail;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;

namespace ApiPerleRare.Controllers;

[Route("api/[controller]")]
[EnableCors]
[ApiController]
[Authorize(Roles = "Admin")]
public class MailOutboxController : ControllerBase
{
	private readonly IMailOutbox _outbox;

	public MailOutboxController(IMailOutbox outbox)
	{
		_outbox = outbox;
	}

	[HttpGet]
	public IActionResult Recent()
	{
		return Ok(_outbox.Recent(40));
	}
}
