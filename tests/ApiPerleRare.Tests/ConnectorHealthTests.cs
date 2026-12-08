using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Connectors;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ApiPerleRare.Tests;

public class ConnectorHealthTests
{
	[Fact]
	public void Catalog_lists_the_admin_connectors_without_secrets()
	{
		IConfiguration config = Config(new Dictionary<string, string>
		{
			["AppSettings:YanportToken"] = "yan-secret-value",
			["AppSettings:ApifyToken"] = "apify-secret-value",
			["AppSettings:BrevoApiKey"] = "brevo-secret-value",
			["AppSettings:TypeformToken"] = "",
			["AppSettings:CalApiKey"] = "",
			["ConnectionStrings:Exchange"] = "Server=ex2.mail.ovh.net;Username=contact@perle-rare.com;Password=hidden-pass",
		});

		IReadOnlyList<ConnectorProbePlan> plans = ConnectorCatalog.Build(config);
		Assert.Equal(
			"yanport,localhost,apify,donnees-publiques,brevo,typeform,exchange,wordpress,calcom,zapier",
			string.Join(",", plans.Select((ConnectorProbePlan plan) => plan.Id)));
		Assert.Equal("Yanport", plans[0].Label);
		Assert.Equal("localhost", plans[1].Label);
		Assert.Equal("Données publiques", plans[3].Label);
		Assert.Equal("connecteur", plans[0].Kind);
		Assert.Equal("mcp", plans[2].Kind);
		Assert.True(plans[0].Configured);
		Assert.False(plans[5].Configured);
		Assert.False(plans[8].Configured);
		Assert.Equal("Zapier", plans[9].Label);
		Assert.Equal("mcp", plans[9].Kind);
		Assert.True(plans[9].Configured);
		Assert.Equal("ex2.mail.ovh.net", plans[6].TcpHost);
		Assert.Equal(993, plans[6].TcpPort);
		Assert.Equal(25, plans[1].TcpPort);
		string dumped = string.Join("\n", plans.Select((ConnectorProbePlan plan) => plan.SuccessDetail + "|" + plan.FailDetail + "|" + plan.MissingDetail + "|" + plan.Url));
		Assert.DoesNotContain("hidden-pass", dumped);
		Assert.DoesNotContain("yan-secret-value", dumped);
		Assert.DoesNotContain("brevo-secret-value", dumped);
	}

	[Fact]
	public void ExchangeHost_reads_server_only()
	{
		Assert.Equal("ex2.mail.ovh.net", ConnectorCatalog.ExchangeHost("Server=ex2.mail.ovh.net"));
		Assert.Equal("ex2.mail.ovh.net", ConnectorCatalog.ExchangeHost("Server=ex2.mail.ovh.net;Password=secret"));
		Assert.Equal("", ConnectorCatalog.ExchangeHost(""));
		Assert.Equal("", ConnectorCatalog.ExchangeHost(null));
	}

	[Fact]
	public void InterpretHttp_distinguishes_connected_error_and_missing()
	{
		DateTime now = new DateTime(2026, 12, 7, 18, 0, 0, DateTimeKind.Utc);
		ConnectorProbePlan plan = ConnectorCatalog.Build(Config(new Dictionary<string, string>
		{
			["AppSettings:YanportToken"] = "yan-secret-value",
		})).First((ConnectorProbePlan item) => item.Id == "yanport");

		Assert.Equal("connected", ConnectorCatalog.InterpretHttp(plan, 200, now).State);
		Assert.Equal("error", ConnectorCatalog.InterpretHttp(plan, 401, now).State);
		Assert.Equal("Accès refusé", ConnectorCatalog.InterpretHttp(plan, 403, now).Detail);
		Assert.Equal("Quota atteint", ConnectorCatalog.InterpretHttp(plan, 429, now).Detail);
		Assert.Equal("Injoignable", ConnectorCatalog.InterpretHttp(plan, 0, now).Detail);
		Assert.Equal("HTTP 500", ConnectorCatalog.InterpretHttp(plan, 500, now).Detail);

		ConnectorProbePlan missing = ConnectorCatalog.Build(Config(new Dictionary<string, string>())).First((ConnectorProbePlan item) => item.Id == "brevo");
		ConnectorStatusRow absent = ConnectorCatalog.InterpretHttp(missing, 500, now);
		Assert.Equal("missing", absent.State);
		Assert.Contains("BrevoApiKey", absent.Detail);

		ConnectorProbePlan zapier = ConnectorCatalog.Build(Config(new Dictionary<string, string>())).First((ConnectorProbePlan item) => item.Id == "zapier");
		ConnectorStatusRow zapierAnon = ConnectorCatalog.InterpretHttp(zapier, 401, now);
		Assert.Equal("missing", zapierAnon.State);
		Assert.Contains("mcp.zapier.com", zapierAnon.Detail);
		Assert.Equal("connected", ConnectorCatalog.InterpretHttp(zapier, 200, now).State);
	}

	[Fact]
	public void PublicDetail_strips_the_credential()
	{
		Assert.Equal("échec •••• suite", ConnectorCatalog.PublicDetail("échec Bearer yan-secret-value suite", "Bearer yan-secret-value"));
		Assert.DoesNotContain("yan-secret-value", ConnectorCatalog.PublicDetail("token yan-secret-value refusé", "yan-secret-value"));
	}

	[Fact]
	public async Task CheckAll_skips_unconfigured_calls_and_counts_errors()
	{
		FakeTransport transport = new FakeTransport();
		ConnectorHealthService service = new ConnectorHealthService(Config(new Dictionary<string, string>
		{
			["AppSettings:YanportToken"] = "yan-secret-value",
			["AppSettings:ApifyToken"] = "apify-secret-value",
			["ConnectionStrings:Exchange"] = "Server=ex2.mail.ovh.net",
		}), transport);
		transport.HttpStatus = (string url) => url.Contains("yanport", StringComparison.OrdinalIgnoreCase) ? 401 : 200;
		transport.TcpOpen = (string host, int port) => port == 25;

		ConnectorStatusReport report = await service.CheckAllAsync(CancellationToken.None);

		Assert.Equal(10, report.Items.Length);
		Assert.Equal(2, report.ErrorCount);
		Assert.Equal("error", report.Items.First((ConnectorStatusRow row) => row.Id == "yanport").State);
		Assert.Equal("connected", report.Items.First((ConnectorStatusRow row) => row.Id == "localhost").State);
		Assert.Equal("error", report.Items.First((ConnectorStatusRow row) => row.Id == "exchange").State);
		Assert.Equal("missing", report.Items.First((ConnectorStatusRow row) => row.Id == "brevo").State);
		Assert.DoesNotContain(transport.Urls, (string url) => url.Contains("brevo", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain(transport.Urls, (string url) => url.Contains("typeform", StringComparison.OrdinalIgnoreCase));
		Assert.DoesNotContain(transport.Urls, (string url) => url.Contains("cal.com", StringComparison.OrdinalIgnoreCase));
		Assert.Contains(transport.Urls, (string url) => url.Contains("geo.api.gouv.fr", StringComparison.OrdinalIgnoreCase));
		Assert.Contains(transport.Urls, (string url) => url.Contains("mcp.zapier.com", StringComparison.OrdinalIgnoreCase));
		Assert.Equal("connected", report.Items.First((ConnectorStatusRow row) => row.Id == "zapier").State);
		string json = string.Join(" ", report.Items.Select((ConnectorStatusRow row) => row.Detail));
		Assert.DoesNotContain("yan-secret-value", json);
		Assert.DoesNotContain("apify-secret-value", json);
	}

	[Fact]
	public async Task Restart_checks_only_the_named_connector()
	{
		FakeTransport transport = new FakeTransport();
		ConnectorHealthService service = new ConnectorHealthService(Config(new Dictionary<string, string>
		{
			["AppSettings:ApifyToken"] = "apify-secret-value",
		}), transport);
		transport.HttpStatus = (string url) => 200;

		ConnectorStatusRow row = await service.RestartAsync("Apify", CancellationToken.None);
		ConnectorStatusRow unknown = await service.RestartAsync("nope", CancellationToken.None);

		Assert.Equal("connected", row.State);
		Assert.Equal("apify", row.Id);
		Assert.Null(unknown);
		Assert.Single(transport.Urls);
		Assert.Contains("api.apify.com", transport.Urls[0]);
	}

	private static IConfiguration Config(Dictionary<string, string> values)
	{
		return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
	}

	private sealed class FakeTransport : IConnectorTransport
	{
		public List<string> Urls { get; } = new List<string>();

		public Func<string, int> HttpStatus { get; set; } = (string url) => 200;

		public Func<string, int, bool> TcpOpen { get; set; } = (string host, int port) => true;

		public Task<int> HttpStatusAsync(string url, string headerName, string headerValue, CancellationToken cancellationToken)
		{
			Urls.Add(url);
			Assert.DoesNotContain("secret", url);
			return Task.FromResult(HttpStatus(url));
		}

		public Task<bool> TcpOpenAsync(string host, int port, int timeoutMs, CancellationToken cancellationToken)
		{
			return Task.FromResult(TcpOpen(host, port));
		}
	}
}
