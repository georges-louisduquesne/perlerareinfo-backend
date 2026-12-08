using ApiPerleRare.Helpers;
using Xunit;

namespace ApiPerleRare.Tests;

public class EncodingHelperPerfTests
{
	[Fact]
	public void FixEncoding_leaves_clean_utf8_unchanged()
	{
		string input = "Prospect Actif — rue de l'École";
		Assert.Same(input, EncodingHelper.FixEncoding(input));
	}

	[Fact]
	public void FixEncoding_still_repairs_mojibake()
	{
		Assert.Equal("café", EncodingHelper.FixEncoding("cafÃ©"));
	}

	[Fact]
	public void FixEncoding_repairs_email_signature_stored_as_utf8_in_latin1()
	{
		string broken = "6 place Vend\u00C3\u00B4me<br>Chasseur immobilier \u00C3\u00A0 l\u00E2\u20AC\u2122achat<br>Une \u00C3\u00A9quipe<br>n\u00C2\u00B0CPI";
		string repaired = EncodingHelper.FixEncoding(broken);
		Assert.Contains("Vendôme", repaired);
		Assert.Contains("à l'achat", repaired);
		Assert.Contains("équipe", repaired);
		Assert.Contains("n°CPI", repaired);
		Assert.DoesNotContain("Vend\u00C3", repaired);
	}
}
