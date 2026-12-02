using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ApiPerleRare.Application.Conseillers;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ApiPerleRare.Tests;

public class FirebaseMobileAccessLookupTests
{
	[Fact]
	public void IsAgentCommercialActif_accepts_only_active_agent_commercial()
	{
		Assert.True(FirebaseMobileAccessLookup.IsAgentCommercialActif("Agent commercial", 1));
		Assert.True(FirebaseMobileAccessLookup.IsAgentCommercialActif("  agent  COMMERCIAL ", 1));
		Assert.False(FirebaseMobileAccessLookup.IsAgentCommercialActif("Agent commercial", 0));
		Assert.False(FirebaseMobileAccessLookup.IsAgentCommercialActif("Agent commercial", null));
		Assert.False(FirebaseMobileAccessLookup.IsAgentCommercialActif("Associé", 1));
		Assert.False(FirebaseMobileAccessLookup.IsAgentCommercialActif("Candidat", 1));
		Assert.False(FirebaseMobileAccessLookup.IsAgentCommercialActif("Qualité", 1));
		Assert.False(FirebaseMobileAccessLookup.IsAgentCommercialActif("", 1));
		Assert.False(FirebaseMobileAccessLookup.IsAgentCommercialActif(null, 1));
	}

	[Fact]
	public void IsPerleRareMailbox_accepts_only_perle_rare_com_within_limit()
	{
		Assert.True(FirebaseMobileAccessLookup.IsPerleRareMailbox("ada@perle-rare.com"));
		Assert.True(FirebaseMobileAccessLookup.IsPerleRareMailbox("  Ada.Lovelace@PERLE-RARE.COM "));
		Assert.False(FirebaseMobileAccessLookup.IsPerleRareMailbox("ada@perle-rare.info"));
		Assert.False(FirebaseMobileAccessLookup.IsPerleRareMailbox("ada@gmail.com"));
		Assert.False(FirebaseMobileAccessLookup.IsPerleRareMailbox("@perle-rare.com"));
		Assert.False(FirebaseMobileAccessLookup.IsPerleRareMailbox(""));
		Assert.False(FirebaseMobileAccessLookup.IsPerleRareMailbox(null));
		Assert.False(FirebaseMobileAccessLookup.IsPerleRareMailbox(new string('a', 40) + "@perle-rare.com"));
	}

	[Fact]
	public void ParseLookupResponse_distinguishes_existing_absent_and_invalid()
	{
		Assert.Equal(true, FirebaseMobileAccessLookup.ParseLookupResponse("{\"users\":[{\"localId\":\"u1\",\"email\":\"ada@perle-rare.com\"}]}"));
		Assert.Equal(false, FirebaseMobileAccessLookup.ParseLookupResponse("{}"));
		Assert.Equal(false, FirebaseMobileAccessLookup.ParseLookupResponse("{\"users\":[]}"));
		Assert.Null(FirebaseMobileAccessLookup.ParseLookupResponse(""));
		Assert.Null(FirebaseMobileAccessLookup.ParseLookupResponse("not-json"));
		Assert.Null(FirebaseMobileAccessLookup.ParseLookupResponse("{\"users\":\"bad\"}"));
	}

	[Fact]
	public void ResolveServiceAccountPath_prefers_env_then_config_then_default()
	{
		var cfg = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string>
			{
				["AppSettings:FirebaseServiceAccountPath"] = "/cfg/sa.json",
			})
			.Build();

		Assert.Equal("/env/sa.json", FirebaseMobileAccessLookup.ResolveServiceAccountPath(
			cfg,
			key => key == "PR_FIREBASE_SERVICE_ACCOUNT" ? "/env/sa.json" : null,
			path => path == "/env/sa.json" || path == "/cfg/sa.json"));

		Assert.Equal("/cfg/sa.json", FirebaseMobileAccessLookup.ResolveServiceAccountPath(
			cfg,
			_ => null,
			path => path == "/cfg/sa.json"));

		Assert.Equal(FirebaseMobileAccessLookup.DefaultServiceAccountPath, FirebaseMobileAccessLookup.ResolveServiceAccountPath(
			cfg,
			_ => null,
			path => path == FirebaseMobileAccessLookup.DefaultServiceAccountPath));

		Assert.Null(FirebaseMobileAccessLookup.ResolveServiceAccountPath(
			cfg,
			_ => null,
			_ => false));
	}

	[Fact]
	public void BuildSignedJwt_produces_verifiable_rs256_token()
	{
		using var rsa = RSA.Create(2048);
		string pem = rsa.ExportPkcs8PrivateKeyPem();
		var now = new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero);

		string jwt = FirebaseMobileAccessLookup.BuildSignedJwt(
			"firebase-adminsdk@perle-rare.iam.gserviceaccount.com",
			pem,
			"https://oauth2.googleapis.com/token",
			now);

		string[] parts = jwt.Split('.');
		Assert.Equal(3, parts.Length);

		byte[] signingInput = Encoding.UTF8.GetBytes(parts[0] + "." + parts[1]);
		byte[] signature = FromBase64Url(parts[2]);
		Assert.True(rsa.VerifyData(signingInput, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

		using JsonDocument payload = JsonDocument.Parse(Encoding.UTF8.GetString(FromBase64Url(parts[1])));
		Assert.Equal("firebase-adminsdk@perle-rare.iam.gserviceaccount.com", payload.RootElement.GetProperty("iss").GetString());
		Assert.Equal(FirebaseMobileAccessLookup.IdentityToolkitScope, payload.RootElement.GetProperty("scope").GetString());
		Assert.Equal(now.ToUnixTimeSeconds(), payload.RootElement.GetProperty("iat").GetInt64());
		Assert.Equal(now.ToUnixTimeSeconds() + 3600, payload.RootElement.GetProperty("exp").GetInt64());
	}

	private static byte[] FromBase64Url(string value)
	{
		string padded = value.Replace('-', '+').Replace('_', '/');
		int rem = padded.Length % 4;
		if (rem > 0)
		{
			padded += new string('=', 4 - rem);
		}
		return Convert.FromBase64String(padded);
	}
}
