using System;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Doublons;
using ApiPerleRare.Models;
using ApiPerleRare.ScheduledTasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace ApiPerleRare.Services;

/// <summary>
/// Réalimente la file des groupes à rapprocher à 8 h et à 18 h, heure de Paris.
/// Activé par <c>PR_DOUBLON_CANDIDATS=on</c>.
/// </summary>
public class DoublonCandidateHostedService : IHostedService, IDisposable
{
	private readonly ILogger<DoublonCandidateHostedService> _logger;

	private readonly IServiceScopeFactory _serviceScopeFactory;

	private Timer _timer;

	private int _running;

	public DoublonCandidateHostedService(
		ILogger<DoublonCandidateHostedService> logger,
		IServiceScopeFactory serviceScopeFactory)
	{
		_logger = logger;
		_serviceScopeFactory = serviceScopeFactory;
	}

	public Task StartAsync(CancellationToken stoppingToken)
	{
		_logger.LogInformation(
			"DoublonCandidats actif (contrôle toutes les 30 min, réalimentation à {Morning} h et {Evening} h heure de Paris).",
			DoublonCandidateLogic.MorningHourParis,
			DoublonCandidateLogic.EveningHourParis);
		_timer = new Timer(Tick, null, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(30));
		return Task.CompletedTask;
	}

	public Task StopAsync(CancellationToken stoppingToken)
	{
		_timer?.Change(Timeout.Infinite, 0);
		return Task.CompletedTask;
	}

	public void Dispose()
	{
		_timer?.Dispose();
	}

	private void Tick(object state)
	{
		if (Startup.IsLocalSafe)
		{
			return;
		}
		if (Interlocked.Exchange(ref _running, 1) == 1)
		{
			return;
		}
		try
		{
			using IServiceScope scope = _serviceScopeFactory.CreateScope();
			ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
			MySqlConnection conn = (MySqlConnection)db.Database.GetDbConnection();
			if (conn.State != System.Data.ConnectionState.Open)
			{
				conn.Open();
			}
			DateTime paris = YanportGhostCleanup.ToParisTime(DateTime.UtcNow);
			try
			{
				int linked = DoublonRepublicationLogic.Repair(conn);
				if (linked > 0)
				{
					_logger.LogInformation("DoublonCandidats : {Count} republications rattachées à un groupe déjà confirmé.", linked);
				}
				else if (linked < 0)
				{
					_logger.LogWarning("DoublonCandidats : rattachement des republications interrompu (volume au-dessus du plafond).");
				}
			}
			catch (Exception republicationEx)
			{
				_logger.LogError(republicationEx, "DoublonCandidats : rattachement des republications");
			}
			int built = DoublonCandidateStore.EnsureFresh(conn);
			if (built >= 0)
			{
				_logger.LogInformation("DoublonCandidats : {Count} groupes en file ({At:HH:mm} Paris).", built, paris);
				db.ScheduledTaskLogs.Add(new ScheduledTaskLogs
				{
					StlNom = DoublonCandidateLogic.TaskLogName,
					StlDateDebut = paris,
					StlDateFin = YanportGhostCleanup.ToParisTime(DateTime.UtcNow),
					StlResults = built + " groupes",
				});
				db.SaveChanges();
			}
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "DoublonCandidats");
		}
		finally
		{
			Interlocked.Exchange(ref _running, 0);
		}
	}
}
