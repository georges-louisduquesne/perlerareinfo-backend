using ApiPerleRare.Application.Agences;
using Xunit;

namespace ApiPerleRare.Tests;

public class Top30AgencesQueryTests
{
	[Fact]
	public void Sql_ranks_agencies_by_deduped_properties_of_the_contact_selection()
	{
		string sql = Top30AgencesQuery.Sql;
		Assert.Contains("FROM property_contact pc", sql);
		Assert.Contains("pc.PC_RefContact = @contactId", sql);
		Assert.Contains("pc.PC_Actif = 1", sql);
		Assert.Contains("INNER JOIN property p ON p.P_PropertyId = pc.PC_PropertyId", sql);
		Assert.Contains("INNER JOIN rel_property_inter_direct r ON r.P_PropertyId = p.P_PropertyId", sql);
		Assert.Contains("INNER JOIN intermediaires_directs id ON id.I_RefIntermediaire = r.I_RefIntermediaire", sql);
		Assert.Contains("COUNT(DISTINCT COALESCE(NULLIF(p.P_DoublonPropertyId, ''), p.P_PropertyId)) AS Nb", sql);
		Assert.Contains("ORDER BY Nb DESC, id.I_NomIntermediaire", sql);
		Assert.Contains("LIMIT 30", sql);
		Assert.Equal(30, Top30AgencesQuery.Limit);
		Assert.DoesNotContain("annonces_refcontact", sql);
		Assert.DoesNotContain("AG_TelAnnonceur", sql);
	}
}
