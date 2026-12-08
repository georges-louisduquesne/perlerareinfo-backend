using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace ApiPerleRare.Application.Connectors;

public interface IConnectorTransport
{
	Task<int> HttpStatusAsync(string url, string headerName, string headerValue, CancellationToken cancellationToken);

	Task<bool> TcpOpenAsync(string host, int port, int timeoutMs, CancellationToken cancellationToken);
}

public interface IConnectorHealth
{
	Task<ConnectorStatusReport> CheckAllAsync(CancellationToken cancellationToken);

	Task<ConnectorStatusRow> RestartAsync(string id, CancellationToken cancellationToken);
}

public sealed class ConnectorStatusReport
{
	public ConnectorStatusRow[] Items { get; set; }

	public int ErrorCount { get; set; }
}

public sealed class ConnectorStatusRow
{
	public string Id { get; set; }

	public string Label { get; set; }

	public string Kind { get; set; }

	public string State { get; set; }

	public string Detail { get; set; }

	public string CheckedAt { get; set; }
}

internal sealed class ConnectorProbePlan
{
	public string Id { get; init; }

	public string Label { get; init; }

	public string Kind { get; init; }

	public bool Configured { get; init; }

	public string MissingDetail { get; init; }

	public string Mode { get; init; }

	public string Url { get; init; }

	public string HeaderName { get; init; }

	public string HeaderValue { get; init; }

	public string TcpHost { get; init; }

	public int TcpPort { get; init; }

	public string SuccessDetail { get; init; }

	public string FailDetail { get; init; }

	public string UnauthenticatedDetail { get; init; }
}

internal static class ConnectorCatalog
{
	public const int TcpTimeoutMs = 4000;

	public static IReadOnlyList<ConnectorProbePlan> Build(IConfiguration configuration)
	{
		string yanport = Setting(configuration, "YanportToken");
		string apify = Setting(configuration, "ApifyToken");
		string typeform = Setting(configuration, "TypeformToken");
		string brevo = Setting(configuration, "BrevoApiKey");
		string cal = Setting(configuration, "CalApiKey");
		string exchangeHost = ExchangeHost(configuration?["ConnectionStrings:Exchange"]);
		return new[]
		{
			Http("yanport", "Yanport", "connecteur", yanport, "Clé absente (AppSettings:YanportToken)", "https://api.yanport.com/properties?size=1", "Authorization", Bearer(yanport), "API Yanport"),
			Tcp("localhost", "localhost", "connecteur", true, "", "127.0.0.1", 25, "Relais SMTP 127.0.0.1:25", "Relais SMTP injoignable"),
			Http("apify", "Apify", "mcp", apify, "Clé absente (AppSettings:ApifyToken)", "https://api.apify.com/v2/users/me", "Authorization", Bearer(apify), "API Apify"),
			Http("donnees-publiques", "Données publiques", "mcp", "ok", "", "https://geo.api.gouv.fr/communes?code=75056&fields=nom", "", "", "geo.api.gouv.fr"),
			Http("brevo", "Brevo", "mcp", brevo, "Clé absente (AppSettings:BrevoApiKey)", "https://api.brevo.com/v3/account", "api-key", brevo, "API Brevo"),
			Http("typeform", "Typeform", "connecteur", typeform, "Clé absente (AppSettings:TypeformToken)", "https://api.typeform.com/me", "Authorization", Bearer(typeform), "API Typeform"),
			Tcp("exchange", "OVH Exchange", "connecteur", !string.IsNullOrWhiteSpace(exchangeHost), "Hôte absent (ConnectionStrings:Exchange)", exchangeHost, 993, "IMAP " + exchangeHost + ":993", "Port IMAP injoignable"),
			Http("wordpress", "WordPress", "mcp", "ok", "", "https://perle-rare.com/", "", "", "perle-rare.com"),
			Http("calcom", "Cal.com", "mcp", cal, "Clé absente (AppSettings:CalApiKey)", "https://api.cal.com/v2/me", "Authorization", Bearer(cal), "API Cal.com"),
			Http("zapier", "Zapier", "mcp", "ok", "", "https://mcp.zapier.com/api/v1/connect", "", "", "MCP Zapier", "Compte Zapier : Cursor, Settings, Tools et MCP, Connect. E-mail et mot de passe sur mcp.zapier.com."),
		};
	}

	public static ConnectorProbePlan Find(IConfiguration configuration, string id)
	{
		string key = (id ?? "").Trim();
		if (key.Length == 0)
		{
			return null;
		}
		return Build(configuration).FirstOrDefault((ConnectorProbePlan plan) => string.Equals(plan.Id, key, StringComparison.OrdinalIgnoreCase));
	}

	public static string ExchangeHost(string connectionString)
	{
		if (string.IsNullOrWhiteSpace(connectionString))
		{
			return "";
		}
		foreach (string part in connectionString.Split(';'))
		{
			int eq = part.IndexOf('=');
			if (eq <= 0)
			{
				continue;
			}
			string name = part.Substring(0, eq).Trim();
			if (name.Equals("Server", StringComparison.OrdinalIgnoreCase) || name.Equals("Host", StringComparison.OrdinalIgnoreCase))
			{
				return part.Substring(eq + 1).Trim();
			}
		}
		return "";
	}

	public static string PublicDetail(string raw, string secret)
	{
		string text = string.IsNullOrWhiteSpace(raw) ? "" : raw.Replace("\r", " ").Replace("\n", " ").Trim();
		if (!string.IsNullOrWhiteSpace(secret) && secret.Length >= 6)
		{
			text = text.Replace(secret, "••••");
			string bearer = "Bearer " + secret;
			text = text.Replace(bearer, "••••");
		}
		if (text.Length > 160)
		{
			text = text.Substring(0, 160);
		}
		return text;
	}

	public static ConnectorStatusRow InterpretHttp(ConnectorProbePlan plan, int statusCode, DateTime utcNow)
	{
		if (!plan.Configured)
		{
			return Row(plan, "missing", plan.MissingDetail, utcNow);
		}
		if (statusCode >= 200 && statusCode < 300)
		{
			return Row(plan, "connected", plan.SuccessDetail, utcNow);
		}
		if (statusCode == 401 || statusCode == 403)
		{
			if (!string.IsNullOrWhiteSpace(plan.UnauthenticatedDetail))
			{
				return Row(plan, "missing", plan.UnauthenticatedDetail, utcNow);
			}
			return Row(plan, "error", "Accès refusé", utcNow);
		}
		if (statusCode == 429)
		{
			return Row(plan, "error", "Quota atteint", utcNow);
		}
		if (statusCode <= 0)
		{
			return Row(plan, "error", string.IsNullOrWhiteSpace(plan.FailDetail) ? "Injoignable" : plan.FailDetail, utcNow);
		}
		return Row(plan, "error", "HTTP " + statusCode, utcNow);
	}

	public static ConnectorStatusRow InterpretTcp(ConnectorProbePlan plan, bool open, DateTime utcNow)
	{
		if (!plan.Configured)
		{
			return Row(plan, "missing", plan.MissingDetail, utcNow);
		}
		return open
			? Row(plan, "connected", plan.SuccessDetail, utcNow)
			: Row(plan, "error", plan.FailDetail, utcNow);
	}

	public static ConnectorStatusRow Row(ConnectorProbePlan plan, string state, string detail, DateTime utcNow)
	{
		return new ConnectorStatusRow
		{
			Id = plan.Id,
			Label = plan.Label,
			Kind = plan.Kind,
			State = state,
			Detail = PublicDetail(detail, plan.HeaderValue),
			CheckedAt = utcNow.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
		};
	}

	private static ConnectorProbePlan Http(string id, string label, string kind, string secret, string missingDetail, string url, string headerName, string headerValue, string successDetail, string unauthenticatedDetail = null)
	{
		bool configured = !string.IsNullOrWhiteSpace(secret);
		return new ConnectorProbePlan
		{
			Id = id,
			Label = label,
			Kind = kind,
			Configured = configured,
			MissingDetail = missingDetail,
			Mode = "http",
			Url = url,
			HeaderName = configured ? headerName : "",
			HeaderValue = configured ? headerValue : "",
			SuccessDetail = successDetail,
			FailDetail = "Injoignable",
			UnauthenticatedDetail = unauthenticatedDetail,
		};
	}

	private static ConnectorProbePlan Tcp(string id, string label, string kind, bool configured, string missingDetail, string host, int port, string successDetail, string failDetail)
	{
		return new ConnectorProbePlan
		{
			Id = id,
			Label = label,
			Kind = kind,
			Configured = configured,
			MissingDetail = missingDetail,
			Mode = "tcp",
			TcpHost = host ?? "",
			TcpPort = port,
			SuccessDetail = successDetail,
			FailDetail = failDetail,
		};
	}

	private static string Setting(IConfiguration configuration, string name)
	{
		return (configuration?["AppSettings:" + name] ?? "").Trim();
	}

	private static string Bearer(string token)
	{
		return string.IsNullOrWhiteSpace(token) ? "" : "Bearer " + token.Trim();
	}
}

public sealed class ConnectorHealthService : IConnectorHealth
{
	private readonly IConfiguration _configuration;

	private readonly IConnectorTransport _transport;

	public ConnectorHealthService(IConfiguration configuration, IConnectorTransport transport)
	{
		_configuration = configuration;
		_transport = transport;
	}

	public async Task<ConnectorStatusReport> CheckAllAsync(CancellationToken cancellationToken)
	{
		ConnectorProbePlan[] plans = ConnectorCatalog.Build(_configuration).ToArray();
		ConnectorStatusRow[] rows = await Task.WhenAll(plans.Select((ConnectorProbePlan plan) => ProbeAsync(plan, cancellationToken)));
		return new ConnectorStatusReport
		{
			Items = rows,
			ErrorCount = rows.Count((ConnectorStatusRow row) => row.State == "error"),
		};
	}

	public Task<ConnectorStatusRow> RestartAsync(string id, CancellationToken cancellationToken)
	{
		ConnectorProbePlan plan = ConnectorCatalog.Find(_configuration, id);
		if (plan == null)
		{
			return Task.FromResult<ConnectorStatusRow>(null);
		}
		return ProbeAsync(plan, cancellationToken);
	}

	private async Task<ConnectorStatusRow> ProbeAsync(ConnectorProbePlan plan, CancellationToken cancellationToken)
	{
		DateTime now = DateTime.UtcNow;
		try
		{
			if (!plan.Configured)
			{
				return ConnectorCatalog.Row(plan, "missing", plan.MissingDetail, now);
			}
			if (plan.Mode == "tcp")
			{
				bool open = await _transport.TcpOpenAsync(plan.TcpHost, plan.TcpPort, ConnectorCatalog.TcpTimeoutMs, cancellationToken);
				return ConnectorCatalog.InterpretTcp(plan, open, now);
			}
			int status = await _transport.HttpStatusAsync(plan.Url, plan.HeaderName, plan.HeaderValue, cancellationToken);
			return ConnectorCatalog.InterpretHttp(plan, status, now);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			return ConnectorCatalog.Row(plan, "error", ConnectorCatalog.PublicDetail(ex.Message, plan.HeaderValue), now);
		}
	}
}
