using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ApiPerleRare.Application.Conseillers;

public interface IFirebaseMobileAccessLookup
{
	/// <summary>
	/// Vérifie dans Firebase Auth (Admin Identity Toolkit) si un compte existe pour l'adresse e-mail.
	/// Retourne <c>true</c> si présent, <c>false</c> si absent, <c>null</c> si la vérification a échoué
	/// ou si le compte de service Firebase est indisponible.
	/// </summary>
	Task<bool?> EmailExistsAsync(string email, CancellationToken cancellationToken = default);
}

public sealed class FirebaseMobileAccessLookup : IFirebaseMobileAccessLookup
{
	internal const string AgentCommercialStatut = "agent commercial";
	internal const string MailboxDomain = "@perle-rare.com";
	internal const int MailboxMaxLength = 50;
	internal const string IdentityToolkitScope = "https://www.googleapis.com/auth/identitytoolkit";
	internal const string DefaultServiceAccountPath = "/home/administrateur/perle-rare-firebase-adminsdk-fbsvc-de7297fff4.json";
	private const string DefaultTokenUri = "https://oauth2.googleapis.com/token";

	private static readonly HttpClient SharedHttp = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(10),
	};

	private readonly IConfiguration _configuration;
	private readonly ILogger<FirebaseMobileAccessLookup> _logger;
	private readonly HttpClient _http;
	private readonly SemaphoreSlim _tokenLock = new SemaphoreSlim(1, 1);

	private string _cachedToken;
	private DateTimeOffset _cachedTokenExpiry = DateTimeOffset.MinValue;
	private string _cachedProjectId;

	public FirebaseMobileAccessLookup(IConfiguration configuration, ILogger<FirebaseMobileAccessLookup> logger)
		: this(configuration, logger, SharedHttp)
	{
	}

	internal FirebaseMobileAccessLookup(IConfiguration configuration, ILogger<FirebaseMobileAccessLookup> logger, HttpClient http)
	{
		_configuration = configuration;
		_logger = logger;
		_http = http ?? SharedHttp;
	}

	internal static bool IsAgentCommercialActif(string statut, sbyte? actif)
	{
		if (actif != 1)
		{
			return false;
		}
		return FoldStatut(statut) == AgentCommercialStatut;
	}

	internal static string FoldStatut(string value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return string.Empty;
		}
		string decomposed = value.Normalize(NormalizationForm.FormD);
		var sb = new StringBuilder(decomposed.Length);
		bool prevSpace = false;
		foreach (char ch in decomposed)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
			{
				continue;
			}
			if (char.IsWhiteSpace(ch))
			{
				if (sb.Length > 0 && !prevSpace)
				{
					sb.Append(' ');
					prevSpace = true;
				}
				continue;
			}
			sb.Append(char.ToLowerInvariant(ch));
			prevSpace = false;
		}
		return sb.ToString().Trim();
	}

	internal static bool IsPerleRareMailbox(string email)
	{
		string value = (email ?? string.Empty).Trim();
		int at = value.IndexOf('@');
		return at > 0
			&& value.Length <= MailboxMaxLength
			&& value.EndsWith(MailboxDomain, StringComparison.OrdinalIgnoreCase)
			&& at == value.Length - MailboxDomain.Length;
	}

	internal static string ResolveServiceAccountPath(
		IConfiguration configuration,
		Func<string, string> getEnv = null,
		Func<string, bool> fileExists = null)
	{
		getEnv ??= Environment.GetEnvironmentVariable;
		fileExists ??= File.Exists;
		string[] candidates =
		{
			getEnv("PR_FIREBASE_SERVICE_ACCOUNT"),
			getEnv("GOOGLE_APPLICATION_CREDENTIALS"),
			configuration?["AppSettings:FirebaseServiceAccountPath"],
			DefaultServiceAccountPath,
		};
		foreach (string raw in candidates)
		{
			string path = (raw ?? string.Empty).Trim();
			if (path.Length > 0 && fileExists(path))
			{
				return path;
			}
		}
		return null;
	}

	internal static bool? ParseLookupResponse(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return null;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.ValueKind != JsonValueKind.Object)
			{
				return null;
			}
			if (!doc.RootElement.TryGetProperty("users", out JsonElement users))
			{
				return false;
			}
			if (users.ValueKind != JsonValueKind.Array)
			{
				return null;
			}
			return users.GetArrayLength() > 0;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	internal static string BuildSignedJwt(string clientEmail, string privateKeyPem, string tokenUri, DateTimeOffset now)
	{
		long iat = now.ToUnixTimeSeconds();
		long exp = iat + 3600;
		string headerJson = JsonSerializer.Serialize(new { alg = "RS256", typ = "JWT" });
		string claimJson = JsonSerializer.Serialize(new
		{
			iss = clientEmail,
			sub = clientEmail,
			aud = string.IsNullOrWhiteSpace(tokenUri) ? DefaultTokenUri : tokenUri,
			scope = IdentityToolkitScope,
			iat,
			exp,
		});
		string signingInput = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson))
			+ "."
			+ Base64UrlEncode(Encoding.UTF8.GetBytes(claimJson));
		using var rsa = RSA.Create();
		rsa.ImportFromPem(privateKeyPem);
		byte[] signature = rsa.SignData(
			Encoding.UTF8.GetBytes(signingInput),
			HashAlgorithmName.SHA256,
			RSASignaturePadding.Pkcs1);
		return signingInput + "." + Base64UrlEncode(signature);
	}

	public async Task<bool?> EmailExistsAsync(string email, CancellationToken cancellationToken = default)
	{
		string mailbox = (email ?? string.Empty).Trim();
		if (!IsPerleRareMailbox(mailbox))
		{
			return false;
		}
		try
		{
			var auth = await GetAccessTokenAsync(forceRefresh: false, cancellationToken);
			if (auth == null)
			{
				return null;
			}
			var lookup = await LookupOnceAsync(auth.Value.ProjectId, auth.Value.Token, mailbox, cancellationToken);
			if (lookup.StatusCode == HttpStatusCode.Unauthorized)
			{
				auth = await GetAccessTokenAsync(forceRefresh: true, cancellationToken);
				if (auth == null)
				{
					return null;
				}
				lookup = await LookupOnceAsync(auth.Value.ProjectId, auth.Value.Token, mailbox, cancellationToken);
			}
			if (lookup.StatusCode != HttpStatusCode.OK)
			{
				_logger.LogWarning("Firebase accounts:lookup returned HTTP {Status}", (int)lookup.StatusCode);
				return null;
			}
			return ParseLookupResponse(lookup.Body);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogWarning(ex, "Firebase accounts:lookup failed");
			return null;
		}
	}

	private async Task<(HttpStatusCode StatusCode, string Body)> LookupOnceAsync(
		string projectId,
		string token,
		string mailbox,
		CancellationToken cancellationToken)
	{
		string url = $"https://identitytoolkit.googleapis.com/v1/projects/{Uri.EscapeDataString(projectId)}/accounts:lookup";
		string payload = JsonSerializer.Serialize(new { email = new[] { mailbox } });
		using var request = new HttpRequestMessage(HttpMethod.Post, url)
		{
			Content = new StringContent(payload, Encoding.UTF8, "application/json"),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken);
		string body = await response.Content.ReadAsStringAsync(cancellationToken);
		return (response.StatusCode, body);
	}

	private async Task<(string ProjectId, string Token)?> GetAccessTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
	{
		await _tokenLock.WaitAsync(cancellationToken);
		try
		{
			DateTimeOffset now = DateTimeOffset.UtcNow;
			if (!forceRefresh
				&& !string.IsNullOrEmpty(_cachedToken)
				&& !string.IsNullOrEmpty(_cachedProjectId)
				&& now < _cachedTokenExpiry)
			{
				return (_cachedProjectId, _cachedToken);
			}
			string path = ResolveServiceAccountPath(_configuration);
			if (string.IsNullOrEmpty(path))
			{
				return null;
			}
			string rawJson = await File.ReadAllTextAsync(path, cancellationToken);
			using JsonDocument sa = JsonDocument.Parse(rawJson);
			JsonElement root = sa.RootElement;
			string projectId = ReadString(root, "project_id");
			string clientEmail = ReadString(root, "client_email");
			string privateKey = ReadString(root, "private_key");
			string tokenUri = ReadString(root, "token_uri");
			if (string.IsNullOrWhiteSpace(projectId)
				|| string.IsNullOrWhiteSpace(clientEmail)
				|| string.IsNullOrWhiteSpace(privateKey))
			{
				return null;
			}
			string effectiveTokenUri = string.IsNullOrWhiteSpace(tokenUri) ? DefaultTokenUri : tokenUri;
			string assertion = BuildSignedJwt(clientEmail, privateKey, effectiveTokenUri, now);
			using var form = new FormUrlEncodedContent(new Dictionary<string, string>
			{
				["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
				["assertion"] = assertion,
			});
			using HttpResponseMessage response = await _http.PostAsync(effectiveTokenUri, form, cancellationToken);
			string body = await response.Content.ReadAsStringAsync(cancellationToken);
			if (!response.IsSuccessStatusCode)
			{
				_logger.LogWarning("Firebase OAuth token exchange returned HTTP {Status}", (int)response.StatusCode);
				return null;
			}
			using JsonDocument tokenDoc = JsonDocument.Parse(body);
			string accessToken = ReadString(tokenDoc.RootElement, "access_token");
			if (string.IsNullOrWhiteSpace(accessToken))
			{
				return null;
			}
			int expiresIn = 3600;
			if (tokenDoc.RootElement.TryGetProperty("expires_in", out JsonElement expEl) && expEl.TryGetInt32(out int parsedExp) && parsedExp > 120)
			{
				expiresIn = parsedExp;
			}
			_cachedProjectId = projectId;
			_cachedToken = accessToken;
			_cachedTokenExpiry = now.AddSeconds(expiresIn - 300);
			return (projectId, accessToken);
		}
		finally
		{
			_tokenLock.Release();
		}
	}

	private static string ReadString(JsonElement root, string property)
	{
		return root.TryGetProperty(property, out JsonElement el) && el.ValueKind == JsonValueKind.String
			? el.GetString()
			: null;
	}

	private static string Base64UrlEncode(byte[] bytes)
	{
		return Convert.ToBase64String(bytes)
			.TrimEnd('=')
			.Replace('+', '-')
			.Replace('/', '_');
	}
}
