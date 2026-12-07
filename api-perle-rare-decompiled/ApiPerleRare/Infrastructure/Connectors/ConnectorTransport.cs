using System;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Application.Connectors;

namespace ApiPerleRare.Infrastructure.Connectors;

public sealed class ConnectorTransport : IConnectorTransport
{
	public const string HttpClientName = "connector-health";

	private readonly IHttpClientFactory _httpClientFactory;

	public ConnectorTransport(IHttpClientFactory httpClientFactory)
	{
		_httpClientFactory = httpClientFactory;
	}

	public async Task<int> HttpStatusAsync(string url, string headerName, string headerValue, CancellationToken cancellationToken)
	{
		try
		{
			HttpClient client = _httpClientFactory.CreateClient(HttpClientName);
			using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.TryAddWithoutValidation("Accept", "application/json");
			if (!string.IsNullOrWhiteSpace(headerName) && !string.IsNullOrWhiteSpace(headerValue))
			{
				request.Headers.TryAddWithoutValidation(headerName, headerValue);
			}
			using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			return (int)response.StatusCode;
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch
		{
			return 0;
		}
	}

	public async Task<bool> TcpOpenAsync(string host, int port, int timeoutMs, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(host) || port <= 0)
		{
			return false;
		}
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(500, timeoutMs)));
		try
		{
			using TcpClient client = new TcpClient();
			await client.ConnectAsync(host, port, timeout.Token);
			return client.Connected;
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return false;
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch
		{
			return false;
		}
	}
}
