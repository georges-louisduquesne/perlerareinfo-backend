namespace ApiPerleRare.Application.Agences;

/// <summary>
/// Top 30 des agences qui ont au moins un bien actif de la sélection Recherche
/// du contact (<c>property_contact</c>). Le volume compte les biens physiques
/// distincts (<c>P_DoublonPropertyId</c>, sinon <c>P_PropertyId</c>).
/// </summary>
internal static class Top30AgencesQuery
{
	internal const int Limit = 30;

	internal const string Sql = @"
SELECT
  id.I_RefIntermediaire,
  id.I_NomIntermediaire,
  id.I_Standing,
  id.I_DiffusionSitePropre,
  id.I_Intercabinet,
  id.I_GroupeEventuel,
  id.I_QualiteRelation,
  id.I_AdhIntercabinet,
  id.I_Adresse1,
  id.I_CodePostal,
  id.I_Ville,
  id.I_Telephone,
  id.I_Telephone2,
  id.I_Logo,
  id.I_Actif,
  COUNT(DISTINCT COALESCE(NULLIF(p.P_DoublonPropertyId, ''), p.P_PropertyId)) AS Nb
FROM property_contact pc
INNER JOIN property p ON p.P_PropertyId = pc.PC_PropertyId
INNER JOIN rel_property_inter_direct r ON r.P_PropertyId = p.P_PropertyId
INNER JOIN intermediaires_directs id ON id.I_RefIntermediaire = r.I_RefIntermediaire
WHERE pc.PC_RefContact = @contactId
  AND pc.PC_Actif = 1
GROUP BY
  id.I_RefIntermediaire,
  id.I_NomIntermediaire,
  id.I_Standing,
  id.I_DiffusionSitePropre,
  id.I_Intercabinet,
  id.I_GroupeEventuel,
  id.I_QualiteRelation,
  id.I_AdhIntercabinet,
  id.I_Adresse1,
  id.I_CodePostal,
  id.I_Ville,
  id.I_Telephone,
  id.I_Telephone2,
  id.I_Logo,
  id.I_Actif
ORDER BY Nb DESC, id.I_NomIntermediaire
LIMIT 30";
}
