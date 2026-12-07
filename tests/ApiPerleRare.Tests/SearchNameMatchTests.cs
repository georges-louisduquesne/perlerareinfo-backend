using System.Linq;
using ApiPerleRare.Services;
using Xunit;

namespace ApiPerleRare.Tests;

public class SearchNameMatchTests
{
	[Fact]
	public void Two_words_match_prenom_and_nom_in_either_order()
	{
		string clause = SearchNameMatch.SqlOrClause("C_Prenom", "C_NomFamille", "alexandre giquello", SearchQueryType.StartsWith);
		Assert.Contains("(C_Prenom like @nt0 OR C_NomFamille like @nt0)", clause);
		Assert.Contains("(C_Prenom like @nt1 OR C_NomFamille like @nt1)", clause);
		Assert.Contains("(C_Prenom like @nt0 OR C_Prenom like @nt1)", clause);
		Assert.Contains("(C_NomFamille like @nt0 OR C_NomFamille like @nt1)", clause);
		string[] values = SearchNameMatch.Parameters("C_Prenom", "C_NomFamille", "alexandre giquello", SearchQueryType.StartsWith).Select((pair) => pair.Value).ToArray();
		Assert.Equal(new[] { "alexandre%", "giquello%" }, values);
		string[] reversed = SearchNameMatch.Parameters("C_Prenom", "C_NomFamille", "giquello alexandre", SearchQueryType.StartsWith).Select((pair) => pair.Value).ToArray();
		Assert.Equal(new[] { "giquello%", "alexandre%" }, reversed);
	}

	[Fact]
	public void Exact_tier_does_not_add_a_wildcard()
	{
		string[] values = SearchNameMatch.Parameters("CP_Prenom", "CP_NomFamille", "alexandre giquello", SearchQueryType.Equal).Select((pair) => pair.Value).ToArray();
		Assert.Equal(new[] { "alexandre", "giquello" }, values);
	}

	[Fact]
	public void Contains_tier_keeps_the_whole_phrase()
	{
		Assert.Equal("", SearchNameMatch.SqlOrClause("C_Prenom", "C_NomFamille", "alexandre giquello", SearchQueryType.Contains));
		Assert.Empty(SearchNameMatch.Parameters("C_Prenom", "C_NomFamille", "alexandre giquello", SearchQueryType.Contains));
	}

	[Theory]
	[InlineData("giquello")]
	[InlineData("alexandre")]
	[InlineData("")]
	[InlineData("   ")]
	public void A_single_word_stays_on_the_column_filter(string filter)
	{
		Assert.Equal("", SearchNameMatch.SqlOrClause("C_Prenom", "C_NomFamille", filter, SearchQueryType.StartsWith));
	}

	[Theory]
	[InlineData("06 12 34 56 78")]
	[InlineData("06.12.34.56.78")]
	[InlineData("+33 6 12 34 56 78")]
	[InlineData("alexandre.giquello@exemple.fr")]
	public void Phone_and_email_are_not_split(string filter)
	{
		Assert.True(SearchNameMatch.KeepsWholeFilter(filter));
		Assert.Empty(SearchNameMatch.NameTokens(filter));
		Assert.Equal("", SearchNameMatch.SqlOrClause("ci.C_Prenom", "ci.C_Nom", filter, SearchQueryType.StartsWith));
	}

	[Fact]
	public void Contact_prefix_sql_includes_the_name_clause_and_agence_does_not()
	{
		string contact = SearchService.PrepareCategorySql("B12", "alexandre giquello", "");
		Assert.Contains("C_Prenom like @filter", contact);
		Assert.Contains("C_Prenom like @nt0", contact);
		Assert.Contains("C_NomFamille like @nt1", contact);
		Assert.DoesNotContain("*namewhere*", contact);
		Assert.Equal(new[] { "alexandre%", "giquello%" }, SearchService.NameParameterValues("B12", "alexandre giquello"));
		string exact = SearchService.PrepareCategorySql("B2", "alexandre giquello", "");
		Assert.Contains("C_Prenom like @nt0", exact);
		Assert.Equal(new[] { "alexandre", "giquello" }, SearchService.NameParameterValues("B2", "alexandre giquello"));
		string contains = SearchService.PrepareCategorySql("B22", "alexandre giquello", "");
		Assert.Contains("C_Prenom like @filter", contains);
		Assert.DoesNotContain("@nt0", contains);
		string agence = SearchService.PrepareCategorySql("B14", "alexandre giquello", "");
		Assert.DoesNotContain("@nt0", agence);
		Assert.DoesNotContain("*namewhere*", agence);
		Assert.Contains("CP_Prenom like @filter", SearchService.SelectSql("B1"));
		Assert.Contains("ci.C_Prenom like @filter", SearchService.SelectSql("B3bis"));
		Assert.Contains("ci.C_Prenom like @filter", SearchService.SelectSql("B32"));
	}

	[Fact]
	public void Highlight_marks_each_name_token_and_keeps_a_single_word_prefix()
	{
		Assert.Equal("<span class='hl'>Alexandre</span>", SearchNameMatch.Highlight("Alexandre", "alexandre giquello", "alexandre giquello", SearchQueryType.StartsWith));
		Assert.Equal("<span class='hl'>Giquello</span>", SearchNameMatch.Highlight("Giquello", "giquello alexandre", "giquello alexandre", SearchQueryType.StartsWith));
		Assert.Equal("Autre", SearchNameMatch.Highlight("Autre", "alexandre giquello", "alexandre giquello", SearchQueryType.StartsWith));
		Assert.Equal("<span class='hl'>Giqu</span>ello", SearchNameMatch.Highlight("Giquello", "giqu", "giqu", SearchQueryType.StartsWith));
		Assert.Equal("<span class='hl'>Giquello</span>", SearchNameMatch.Highlight("Giquello", "giquello", "giquello", SearchQueryType.Equal));
		Assert.Equal("06 12 34 56 78", SearchNameMatch.Highlight("06 12 34 56 78", "alexandre giquello", "alexandre giquello", SearchQueryType.Contains));
	}
}
