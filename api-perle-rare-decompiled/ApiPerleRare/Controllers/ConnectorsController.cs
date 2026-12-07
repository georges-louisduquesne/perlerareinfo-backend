using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Connectors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;

namespace ApiPerleRare.Controllers;

[Route("api/[controller]")]
[EnableCors]
[ApiController]
[Authorize(Roles = "Admin")]
public class ConnectorsController : ControllerBase
{
	private readonly IConnectorHealth _health;

	public ConnectorsController(IConnectorHealth health)
	{
		_health = health;
	}

	[HttpGet]
	public async Task<IActionResult> List(CancellationToken cancellationToken)
	{
		return Ok(await _health.CheckAllAsync(cancellationToken));
	}

	[HttpPost("{id}/restart")]
	public async Task<IActionResult> Restart(string id, CancellationToken cancellationToken)
	{
		ConnectorStatusRow row = await _health.RestartAsync(id, cancellationToken);
		if (row == null)
		{
			return NotFound();
		}
		return Ok(row);
	}
}
