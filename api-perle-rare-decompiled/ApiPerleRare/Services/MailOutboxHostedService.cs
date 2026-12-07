using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Exchange;
using ApiPerleRare.Application.Mail;
using ApiPerleRare;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ApiPerleRare.Services;

/// <summary>
/// Envoie la file des mails automatiques. Un échec Exchange reste en base et est réessayé.
/// </summary>
public sealed class MailOutboxHostedService : IHostedService, IDisposable
{
	private readonly ILogger<MailOutboxHostedService> _logger;

	private readonly IServiceScopeFactory _scopes;

	private readonly IConfiguration _configuration;

	private Timer _timer;

	private int _running;

	public MailOutboxHostedService(ILogger<MailOutboxHostedService> logger, IServiceScopeFactory scopes, IConfiguration configuration)
	{
		_logger = logger;
		_scopes = scopes;
		_configuration = configuration;
	}

	public Task StartAsync(CancellationToken stoppingToken)
	{
		_logger.LogInformation("File des e-mails automatiques active.");
		_timer = new Timer(Tick, null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15));
		return Task.CompletedTask;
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
			Poll();
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "File des e-mails automatiques");
		}
		finally
		{
			Interlocked.Exchange(ref _running, 0);
		}
	}

	private void Poll()
	{
		using IServiceScope scope = _scopes.CreateScope();
		IMailOutbox outbox = scope.ServiceProvider.GetRequiredService<IMailOutbox>();
		outbox.ReleaseStuck();
		string password = SendEmailUseCase.SupportPasswordFrom(_configuration);
		if (string.IsNullOrWhiteSpace(password))
		{
			_logger.LogWarning("File des e-mails automatiques : mot de passe de support@ introuvable.");
			return;
		}
		IExchangeService exchange = scope.ServiceProvider.GetRequiredService<IExchangeService>();
		for (int n = 0; n < 10; n++)
		{
			long? id = outbox.ClaimNext();
			if (!id.HasValue)
			{
				return;
			}
			MailOutboxMessage message = outbox.Read(id.Value);
			if (message == null || string.IsNullOrWhiteSpace(message.To))
			{
				outbox.Finish(id.Value, sent: false, message?.Attempts ?? AutomaticMail.MaxAttempts, "Destinataire manquant.");
				continue;
			}
			string[] to = message.To.Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries)
				.Select((string part) => part.Trim())
				.Where((string part) => part.Length > 0)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToArray();
			bool ok;
			string error = null;
			try
			{
				ok = exchange.SendMail(
					message.Subject,
					message.Html ?? string.Empty,
					message.FromName,
					message.FromEmail,
					password,
					to,
					null,
					null,
					null,
					message.HighImportance);
				if (!ok)
				{
					error = "L’envoi Exchange a échoué.";
				}
			}
			catch (Exception ex)
			{
				ok = false;
				error = ex.Message;
				_logger.LogError(ex, "Envoi automatique refusé, file {Id}", id.Value);
			}
			outbox.Finish(id.Value, ok, message.Attempts, error);
			if (ok)
			{
				_logger.LogInformation("E-mail automatique envoyé {Id} : {Subject}", id.Value, message.Subject);
			}
		}
	}

	public Task StopAsync(CancellationToken stoppingToken)
	{
		_timer?.Change(-1, 0);
		return Task.CompletedTask;
	}

	public void Dispose()
	{
		_timer?.Dispose();
	}
}
