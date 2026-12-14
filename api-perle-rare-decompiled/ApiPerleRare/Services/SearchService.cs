using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace ApiPerleRare.Services;

public class SearchService : ISearchService
{
	private class SearchConfig
	{
		public string CategoryId { get; set; }

		public string Category { get; set; }

		public string Select { get; set; }

		public Formula Url { get; set; }

		public SearchConfigRights Rights { get; set; } = SearchConfigRights.Tous;

		public Formula Output { get; set; }

		public SearchQueryType SearchQueryType { get; set; }

		public string TableName { get; set; }

		public string IdField { get; set; }

		public string Color { get; set; }

		public string DefaultColor { get; set; } = "#FFFFFF";

		public bool JoinMode { get; set; }

		public int HasAccessFieldIndex { get; set; }

		public int InactiveFieldIndex { get; set; } = -1;

		public string PrenomField { get; set; }

		public string NomField { get; set; }
	}

	[Flags]
	private enum SearchConfigRights
	{
		Tous = 0,
		Associés = 1,
		Admin = 2
	}

	public class Formula
	{
		private readonly AbstractValue[] _values;

		private Formula(AbstractValue[] values)
		{
			_values = values;
		}

		public static Formula Parse(string output, List<string> fields, string[] fieldsToFilter = null)
		{
			List<AbstractValue> values = new List<AbstractValue>();
			if (output.Contains('@'))
			{
				int pos = 0;
				foreach (Match m in rgx_field.Matches(output))
				{
					if (m.Index > pos)
					{
						values.Add(new ConstValue(output.Substring(pos, m.Index - pos)));
					}
					string fn = m.Groups["field"].Value;
					if (fn == "id")
					{
						values.Add(new FieldValue(0));
					}
					else
					{
						if (!fields.Contains(fn))
						{
							fields.Add(fn);
						}
						if (fieldsToFilter != null && fieldsToFilter.Contains(fn))
						{
							values.Add(new FilteredFieldValue(fields.IndexOf(fn)));
						}
						else
						{
							values.Add(new FieldValue(fields.IndexOf(fn)));
						}
					}
					pos = m.Index + m.Length;
				}
				if (pos < output.Length)
				{
					values.Add(new ConstValue(output.Substring(pos)));
				}
			}
			else
			{
				fields.Add(output);
				values.Add(new FieldValue(1));
			}
			return new Formula(values.ToArray());
		}

		public string Eval(MySqlDataReader reader)
		{
			return Eval(reader, null, SearchQueryType.Contains);
		}

		public string Eval(MySqlDataReader reader, SearchQuery query, SearchQueryType type)
		{
			return string.Concat(_values.Select((AbstractValue o) => o.GetVal(reader, query, type, query != null)));
		}
	}

	private abstract class AbstractValue
	{
		public abstract string GetVal(MySqlDataReader reader, SearchQuery query, SearchQueryType type, bool html);
	}

	private class ConstValue : AbstractValue
	{
		private string _value;

		public ConstValue(string value)
		{
			_value = value;
		}

		public override string GetVal(MySqlDataReader reader, SearchQuery query, SearchQueryType type, bool html)
		{
			return _value;
		}
	}

	private class FieldValue : AbstractValue
	{
		private int _drIndex;

		private static CultureInfo ci_fr = new CultureInfo("fr-fr");

		public FieldValue(int drIndex)
		{
			_drIndex = drIndex;
		}

		public override string GetVal(MySqlDataReader reader, SearchQuery query, SearchQueryType type, bool html)
		{
			if (reader.IsDBNull(_drIndex))
			{
				return "";
			}
			object val = reader.GetValue(_drIndex);
			string sVal = ((!(val is string s)) ? ((val is DateTime dt) ? dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : ((val is MySqlDateTime md) ? $"{md.Day.ToString().PadLeft(2, '0')}/{md.Month.ToString().PadLeft(2, '0')}/{md.Year}" : ((!(val is int i) || 1 == 0) ? Convert.ToString(val, ci_fr) : i.ToString()))) : s);
			string res = EncodingHelper.FixEncoding(sVal);
			if (html)
			{
				return HttpUtility.HtmlEncode(res);
			}
			return res;
		}
	}

	private class FilteredFieldValue : FieldValue
	{
		public FilteredFieldValue(int drIndex)
			: base(drIndex)
		{
		}

		public override string GetVal(MySqlDataReader reader, SearchQuery query, SearchQueryType type, bool html)
		{
			string res = base.GetVal(reader, query, type, html);
			if (!html || query == null)
			{
				return res;
			}
			return SearchNameMatch.Highlight(res, query.Filter, query.HtmlFilter, type);
		}
	}

	private class SearchStore
	{
		public Dictionary<string, HashSet<int>> IdsPerTable { get; set; } = new Dictionary<string, HashSet<int>>();

		public HashSet<int> Ids(string tableName)
		{
			if (!IdsPerTable.TryGetValue(tableName, out HashSet<int> ids))
			{
				ids = new HashSet<int>();
				IdsPerTable.Add(tableName, ids);
			}
			return ids;
		}
	}

	private readonly ApplicationDbContext _dbContext;

	private readonly IUserSessionService _userSessionService;

	private readonly SearchDb _searchDb;

	private static readonly List<SearchConfig> _configs;

	private static Regex rgx_field;

	private const int PAGESIZE = 15;

	private static Regex rgx_urlPage;

	public static int NbConfigs => _configs.Count;

	public static IEnumerable<string> Categories => from c in _configs.Select((SearchConfig c) => c.Category).Distinct()
		orderby c
		select c;

	static SearchService()
	{
		_configs = new List<SearchConfig>();
		rgx_field = new Regex("@(?<field>(?:[a-zA-Z]+\\.)?[a-zA-Z_][a-zA-Z_0-9]*)");
		rgx_urlPage = new Regex("perle-rare\\.info/index\\.php\\?page=(?<page>\\w+)(?:&(?<extra>.+))?$");
		SearchConfig b1 = AddConfig("B1", "Conseiller", "https://perle-rare.info/index.php?page=conseillers_personnels_form&ref=@id", "conseillers_personnels", "@CP_Prenom @CP_NomFamille", SearchConfigRights.Admin, "CP_RefConseiller", new string[3] { "CP_NomFamille", "CP_Prenom", "CP_TelPersonnel" }, "CP_Statut='Agent Commercial' OR CP_Statut='Associé'", "CP_RefConseiller", null, null, null, SearchQueryType.Equal, "#505569", "", "CASE WHEN CP_Actif=1 THEN 0 ELSE 1 END");
		b1.PrenomField = "CP_Prenom";
		b1.NomField = "CP_NomFamille";
		SearchConfig b2 = AddConfig("B2", "Client actif", "https://perle-rare.info/index.php?page=contacts_recherche_form&ref=@id", "contacts_recherche", "@C_Prenom @C_NomFamille (négo: @C_Negociateur)", SearchConfigRights.Tous, "C_RefContact", new string[10] { "C_NomFamille", "C_Prenom", "C_TelPersonnel1", "C_TelPersonnel2", "C_TelProfessionnel1", "C_TelProfessionnel2", "C_TelMobile1", "C_TelMobile2", "C_Mel1", "C_Mel2" }, "C_Statut='CLIENT ACTIF'", "C_RefContact", null, null, null, SearchQueryType.Equal, "#72AC7A", "C_Apporteur=@conseillerid OR C_2emeApporteur=@conseillerid OR C_Negociateur=@conseillerid OR C_2emeNegociateur=@conseillerid OR C_NomFamilleConseiller=@conseillerid OR C_2emeConseiller=@conseillerid OR @isAdmin=1");
		b2.PrenomField = "C_Prenom";
		b2.NomField = "C_NomFamille";
		SearchConfig b3 = AddConfig("B3", "Prospect actif", "https://perle-rare.info/index.php?page=contacts_recherche_form&ref=@id", "contacts_recherche", "@C_Prenom @C_NomFamille (négo: @C_Negociateur)", SearchConfigRights.Tous, "C_RefContact", new string[10] { "C_NomFamille", "C_Prenom", "C_TelPersonnel1", "C_TelPersonnel2", "C_TelProfessionnel1", "C_TelProfessionnel2", "C_TelMobile1", "C_TelMobile2", "C_Mel1", "C_Mel2" }, "C_Statut='PROSPECT ACTIF'", "C_RefContact", null, null, null, SearchQueryType.Equal, "#F3AD4D", "C_Apporteur=@conseillerid OR C_2emeApporteur=@conseillerid OR C_Negociateur=@conseillerid OR C_2emeNegociateur=@conseillerid OR C_NomFamilleConseiller=@conseillerid OR C_2emeConseiller=@conseillerid OR @isAdmin=1");
		b3.PrenomField = "C_Prenom";
		b3.NomField = "C_NomFamille";
		SearchConfig b3bis = AddConfig("B3bis", "Collaborateur actif", "https://perle-rare.info/index.php?popup=interlocuteur&intermed_ref=@id.I_RefIntermediaire&ref_ctcinter=@id", "contact_intermediaire ci", "@ci.C_Prenom @ci.C_Nom (agence: @ci.C_NomIntermediaire)", SearchConfigRights.Tous, "ci.C_RefCtcInter", new string[4] { "ci.C_Nom", "ci.C_Prenom", "ci.C_Tel", "ci.C_Mel" }, "ci.C_Statut='Actif' AND id.I_Actif=1", "ci.C_RefCtcInter", "intermediaires_directs id", "ci.C_RefIntermediaire=id.I_RefIntermediaire", "id.I_RefIntermediaire");
		b3bis.PrenomField = "ci.C_Prenom";
		b3bis.NomField = "ci.C_Nom";
		SearchConfig b4 = AddConfig("B4", "Agence active", "https://perle-rare.info/index.php?popup=inter_direct&ref=@id", "intermediaires_directs", "@I_NomIntermediaire (@I_Adresse1 @I_CodePostal @I_Ville)", SearchConfigRights.Tous, "I_RefIntermediaire", new string[3] { "I_NomIntermediaire", "I_Telephone", "I_Telephone2" }, "I_Actif=1", "I_RefIntermediaire");
		SearchConfig b5 = AddConfig("B5", "Réseau d'agences actif", "https://perle-rare.info/index.php?popup=inter_indirect&ref=@id", "intermediaires_indirects", "@I2_NomInterm_indirect @I2_Categorie", SearchConfigRights.Tous, "I2_RefInterm_indirect", new string[1] { "I2_NomInterm_indirect" }, "I2_Actif=1", "I2_RefInterm_indirect");
		SearchConfig b6 = AddConfig("B6", "Client inactif", "https://perle-rare.info/index.php?page=contacts_recherche_form&ref=@id", "contacts_recherche", "@C_Prenom @C_NomFamille (négo: @C_Negociateur)", SearchConfigRights.Tous, "C_RefContact", new string[10] { "C_NomFamille", "C_Prenom", "C_TelPersonnel1", "C_TelPersonnel2", "C_TelProfessionnel1", "C_TelProfessionnel2", "C_TelMobile1", "C_TelMobile2", "C_Mel1", "C_Mel2" }, "C_Statut='CLIENT MORT'", "C_RefContact", null, null, null, SearchQueryType.Equal, "#72AC7A4C", "C_Apporteur=@conseillerid OR C_2emeApporteur=@conseillerid OR C_Negociateur=@conseillerid OR C_2emeNegociateur=@conseillerid OR C_NomFamilleConseiller=@conseillerid OR C_2emeConseiller=@conseillerid OR @isAdmin=1");
		b6.PrenomField = "C_Prenom";
		b6.NomField = "C_NomFamille";
		SearchConfig b7 = AddConfig("B7", "Candidat", "https://perle-rare.info/index.php?page=conseillers_personnels_form&ref=@id", "conseillers_personnels", "@CP_Prenom @CP_NomFamille", SearchConfigRights.Admin, "CP_RefConseiller", new string[3] { "CP_NomFamille", "CP_Prenom", "CP_TelPersonnel" }, "CP_Statut='Candidat'", "CP_RefConseiller", null, null, null, SearchQueryType.Equal, "#5A819E", "", "CASE WHEN CP_Actif=1 THEN 0 ELSE 1 END");
		b7.PrenomField = "CP_Prenom";
		b7.NomField = "CP_NomFamille";
		SearchConfig b8 = AddConfig("B8", "Prospect inactif", "https://perle-rare.info/index.php?page=contacts_recherche_form&ref=@id", "contacts_recherche", "@C_Prenom @C_NomFamille (négo: @C_Negociateur)", SearchConfigRights.Tous, "C_RefContact", new string[10] { "C_NomFamille", "C_Prenom", "C_TelPersonnel1", "C_TelPersonnel2", "C_TelProfessionnel1", "C_TelProfessionnel2", "C_TelMobile1", "C_TelMobile2", "C_Mel1", "C_Mel2" }, "C_Statut='PROSPECT MORT'", "C_RefContact", null, null, null, SearchQueryType.Equal, "#F3AD4D4C", "C_Apporteur=@conseillerid OR C_2emeApporteur=@conseillerid OR C_Negociateur=@conseillerid OR C_2emeNegociateur=@conseillerid OR C_NomFamilleConseiller=@conseillerid OR C_2emeConseiller=@conseillerid OR @isAdmin=1");
		b8.PrenomField = "C_Prenom";
		b8.NomField = "C_NomFamille";
		SearchConfig b9 = AddConfig("B9", "Agence inactive", "https://perle-rare.info/index.php?popup=inter_direct&ref=@id", "intermediaires_directs", "@I_NomIntermediaire (@I_Adresse1 @I_CodePostal @I_Ville)", SearchConfigRights.Tous, "I_RefIntermediaire", new string[3] { "I_NomIntermediaire", "I_Telephone", "I_Telephone2" }, "I_Actif=0", "I_RefIntermediaire");
		SearchConfig b32 = AddConfig("B32", "Collaborateur inactif", "https://perle-rare.info/index.php?popup=interlocuteur&intermed_ref=@id.I_RefIntermediaire&ref_ctcinter=@id", "contact_intermediaire ci", "@ci.C_Prenom @ci.C_Nom (agence: @ci.C_NomIntermediaire)", SearchConfigRights.Tous, "ci.C_RefCtcInter", new string[4] { "ci.C_Nom", "ci.C_Prenom", "ci.C_Tel", "ci.C_Mel" }, "ci.C_Statut='Inactif'", "ci.C_RefCtcInter", "intermediaires_directs id", "ci.C_RefIntermediaire=id.I_RefIntermediaire", "id.I_RefIntermediaire");
		b32.PrenomField = "ci.C_Prenom";
		b32.NomField = "ci.C_Nom";
		SearchConfig b35 = AddConfig("B35", "Réseau d'agences inactif", "https://perle-rare.info/index.php?popup=inter_indirect&ref=@id", "intermediaires_indirects", "@I2_NomInterm_indirect @I2_Categorie", SearchConfigRights.Tous, "I2_RefInterm_indirect", new string[1] { "I2_NomInterm_indirect" }, "I2_Actif=0", "I2_RefInterm_indirect");
		SearchConfig b10 = AddConfig("B10", "Bien", "https://perle-rare.info/index.php?page=contacts_recherche_form&ref=@id", "biens b", "@b.B_Adresse @b.B_CP @e.E_TypeEvenement @e.E_Date pour le client @e.E_NomContact", SearchConfigRights.Tous, "e.E_RefContact", new string[1] { "b.B_Adresse" }, "", "e.E_RefContact", "evenements e", "e.E_RefBien=b.B_Ref", "e.E_RefEvenement");
		SearchConfig b11 = AddConfig(b1, "B11", SearchQueryType.StartsWith);
		SearchConfig b12 = AddConfig(b2, "B12", SearchQueryType.StartsWith);
		SearchConfig b13 = AddConfig(b3, "B13", SearchQueryType.StartsWith);
		SearchConfig b13bis = AddConfig(b3bis, "B13bis", SearchQueryType.StartsWith);
		SearchConfig b14 = AddConfig(b4, "B14", SearchQueryType.StartsWith);
		SearchConfig b15 = AddConfig(b5, "B15", SearchQueryType.StartsWith);
		SearchConfig b16 = AddConfig(b6, "B16", SearchQueryType.StartsWith);
		SearchConfig b17 = AddConfig(b7, "B17", SearchQueryType.StartsWith);
		SearchConfig b18 = AddConfig(b8, "B18", SearchQueryType.StartsWith);
		SearchConfig b19 = AddConfig(b9, "B19", SearchQueryType.StartsWith);
		SearchConfig b33 = AddConfig(b32, "B33", SearchQueryType.StartsWith);
		SearchConfig b36 = AddConfig(b35, "B36", SearchQueryType.StartsWith);
		SearchConfig b20 = AddConfig(b10, "B20", SearchQueryType.StartsWith);
		SearchConfig b21 = AddConfig(b1, "B21", SearchQueryType.Contains);
		SearchConfig b22 = AddConfig(b2, "B22", SearchQueryType.Contains);
		SearchConfig b23 = AddConfig(b3, "B23", SearchQueryType.Contains);
		SearchConfig b23bis = AddConfig(b3bis, "B23bis", SearchQueryType.Contains);
		SearchConfig b24 = AddConfig(b4, "B24", SearchQueryType.Contains);
		SearchConfig b25 = AddConfig(b5, "B25", SearchQueryType.Contains);
		SearchConfig b26 = AddConfig(b6, "B26", SearchQueryType.Contains);
		SearchConfig b27 = AddConfig(b7, "B27", SearchQueryType.Contains);
		SearchConfig b28 = AddConfig(b8, "B28", SearchQueryType.Contains);
		SearchConfig b29 = AddConfig(b9, "B29", SearchQueryType.Contains);
		SearchConfig b34 = AddConfig(b32, "B34", SearchQueryType.Contains);
		SearchConfig b37 = AddConfig(b35, "B37", SearchQueryType.Contains);
		SearchConfig b30 = AddConfig(b10, "B30", SearchQueryType.Contains);
		SearchConfig b31 = AddConfig("B31", "Client ou prospect", "https://perle-rare.info/index.php?page=contacts_recherche_form&ref=@id", "contacts_recherche", "@C_Prenom @C_NomFamille (négo: @C_Negociateur)", SearchConfigRights.Tous, "C_RefContact", new string[3] { "C_Remarques", "C_Condition_Com", "C_Recherche_Com" }, "(C_Apporteur=@conseillerid OR C_2emeApporteur=@conseillerid OR C_Negociateur=@conseillerid OR C_2emeNegociateur=@conseillerid OR C_NomFamilleConseiller=@conseillerid OR C_2emeConseiller=@conseillerid OR @isAdmin=1) AND C_Statut='PROSPECT MORT'", "C_RefContact", null, null, null, SearchQueryType.Contains);
	}

	private static SearchConfig AddConfig(string categoryId, string category, string url, string tableName, string output, SearchConfigRights rights, string id, string[] fieldsToFilter, string where, string orderByDesc, string joinTableName = null, string joinOn = null, string joinId = null, SearchQueryType searchQueryType = SearchQueryType.Equal, string defaultColor = "#FFFFFF", string hasAccess = "", string inactiveFlagSql = null)
	{
		List<string> fields = new List<string>();
		fields.Add(id);
		Formula outputFormula = Formula.Parse(output, fields, fieldsToFilter);
		Formula urlFormula = Formula.Parse(url, fields);
		int hasAccessFieldIndex;
		if (string.IsNullOrWhiteSpace(hasAccess))
		{
			hasAccessFieldIndex = -1;
		}
		else
		{
			fields.Add("(" + hasAccess + ") AS HasAccess");
			hasAccessFieldIndex = fields.Count - 1;
		}
		int inactiveFieldIndex = -1;
		if (!string.IsNullOrWhiteSpace(inactiveFlagSql))
		{
			fields.Add("(" + inactiveFlagSql + ") AS IsInactive");
			inactiveFieldIndex = fields.Count - 1;
		}
		if (joinTableName != null && joinId == null)
		{
			throw new ArgumentNullException("JoinId", $"Nécessaire pour '{categoryId}/{category}'");
		}
		string select = "SELECT DISTINCT " + string.Join(", ", fields) + " FROM " + tableName;
		if (joinTableName != null)
		{
			select = select + " INNER JOIN " + joinTableName + " ON " + joinOn;
		}
		select += " WHERE (";
		select = select + string.Join(" OR ", fieldsToFilter.Select((string f) => f + " like @filter")) + "*namewhere*) *extrawhere*";
		if (!string.IsNullOrWhiteSpace(where))
		{
			select = select + " AND (" + where + ")";
		}
		select = select + " ORDER BY " + orderByDesc + " DESC";
		if (joinId != null)
		{
			select = select + ", " + joinId + " DESC";
		}
		if (_configs.Any((SearchConfig c) => c.CategoryId == categoryId))
		{
			throw new Exception("Plusieurs configs '" + categoryId + "'");
		}
		SearchConfig searchConfig = new SearchConfig
		{
			CategoryId = categoryId,
			Category = category,
			Select = select,
			Url = urlFormula,
			Rights = rights,
			Output = outputFormula,
			SearchQueryType = searchQueryType,
			TableName = tableName,
			IdField = id,
			DefaultColor = defaultColor,
			JoinMode = (joinId != null),
			HasAccessFieldIndex = hasAccessFieldIndex,
			InactiveFieldIndex = inactiveFieldIndex
		};
		_configs.Add(searchConfig);
		return searchConfig;
	}

	private static SearchConfig AddConfig(SearchConfig model, string categoryId, SearchQueryType searchQueryType)
	{
		if (_configs.Any((SearchConfig c) => c.CategoryId == categoryId))
		{
			throw new Exception("Plusieurs catégories '" + categoryId + "'");
		}
		SearchConfig searchConfig = new SearchConfig
		{
			CategoryId = categoryId,
			SearchQueryType = searchQueryType,
			Category = model.Category,
			Output = model.Output,
			Rights = model.Rights,
			Select = model.Select,
			Url = model.Url,
			TableName = model.TableName,
			IdField = model.IdField,
			DefaultColor = model.DefaultColor,
			JoinMode = model.JoinMode,
			HasAccessFieldIndex = model.HasAccessFieldIndex,
			InactiveFieldIndex = model.InactiveFieldIndex,
			PrenomField = model.PrenomField,
			NomField = model.NomField
		};
		_configs.Add(searchConfig);
		return searchConfig;
	}

	public SearchService(ApplicationDbContext dbContext, IUserSessionService userSessionService, SearchDb searchDb)
	{
		_dbContext = dbContext;
		_userSessionService = userSessionService;
		_searchDb = searchDb;
	}

	public List<SelectResult> Search(SearchQuery query)
	{
		List<SelectResult> res = new List<SelectResult>();
		if (!string.IsNullOrWhiteSpace(query.Filter))
		{
			bool hasChanged = false;
			foreach (SearchConfig config in _configs)
			{
				if (config.Color != null)
				{
					continue;
				}
				lock (this)
				{
					if (config.Color == null)
					{
						RechercheGlobalConfig rgc = _dbContext.RechercheGlobalConfig.Find(config.Category);
						if (rgc == null)
						{
							rgc = new RechercheGlobalConfig
							{
								RgcCategorie = config.Category,
								RgcCouleur = config.DefaultColor
							};
							_dbContext.RechercheGlobalConfig.Add(rgc);
							hasChanged = true;
						}
						config.Color = rgc.RgcCouleur;
					}
				}
			}
			if (hasChanged)
			{
				_dbContext.SaveChanges();
			}
			using MySqlConnection connection = _searchDb.OpenNew();
			SearchConfigRights rights = SearchConfigRights.Tous;
			if (_userSessionService.Statut == "Associé")
			{
				rights |= SearchConfigRights.Associés;
			}
			if (!_userSessionService.Filter)
			{
				rights |= SearchConfigRights.Admin;
			}
			SearchStore searchStore = new SearchStore();
			CancellationToken ct = query.Cancellation;
			List<SearchConfig> allowed = _configs.Where((SearchConfig c) => (c.Rights & rights) == c.Rights).ToList();
			int prefetch = PrefetchSize(query.Max);
			string login = _userSessionService.Login;
			bool mustFilter = _userSessionService.Filter;
			List<List<SearchConfig>> tiers = ConsecutiveTiers(allowed, (SearchConfig c) => c.SearchQueryType);
			for (int t = 0; t < tiers.Count && res.Count < query.Max; t++)
			{
				ct.ThrowIfCancellationRequested();
				List<SearchConfig> tier = tiers[t];
				using MySqlConnection prefetchConnection = connection.Clone();
				prefetchConnection.OpenAsync(ct).GetAwaiter().GetResult();
				for (int i = 0; i < tier.Count && res.Count < query.Max; i++)
				{
					ct.ThrowIfCancellationRequested();
					SearchConfig config2 = tier[i];
					PrefetchedRows prefetched = PrefetchOnConnectionAsync(prefetchConnection, config2, query, login, mustFilter, prefetch, ct).GetAwaiter().GetResult();
					HashSet<int> ids = searchStore.Ids(config2.TableName);
					if (!TakeFromPrefetch(prefetched, ids, res, query.Max - res.Count))
					{
						if (connection.State != System.Data.ConnectionState.Open)
						{
							connection.Open();
						}
						res.AddRange(Search(connection, config2, query, login, searchStore, mustFilter, query.Max - res.Count));
					}
				}
			}
		}
		return res.Take(query.Max).ToList();
	}

	internal sealed class PrefetchedRows
	{
		public List<(int Id, SelectResult Row)> Rows { get; } = new List<(int Id, SelectResult Row)>();

		public bool Truncated { get; set; }
	}

	/// <summary>
	/// Une catégorie n’est lue que tant que la page n’est pas pleine. Les suivantes ne changeraient pas les cartes.
	/// </summary>
	internal static int QueryCountUntilFull(IReadOnlyList<int> hitsPerConfig, int max)
	{
		if (max <= 0 || hitsPerConfig == null)
		{
			return 0;
		}
		int got = 0;
		int queried = 0;
		for (int i = 0; i < hitsPerConfig.Count && got < max; i++)
		{
			queried++;
			int hits = hitsPerConfig[i];
			if (hits > 0)
			{
				got += hits;
			}
		}
		return queried;
	}

	/// <summary>
	/// Enough rows to skip every id already taken this search (at most max) and still fill a sequential page.
	/// </summary>
	internal static int PrefetchSize(int max)
	{
		return Math.Max(max, PAGESIZE) + Math.Max(max, 0);
	}

	/// <summary>
	/// Prefix/exact tiers are cheap enough to run speculatively alongside the previous tier;
	/// "%x%" scans stay on demand.
	/// </summary>
	internal static bool StartsAhead(SearchQueryType type)
	{
		return type != SearchQueryType.Contains;
	}

	internal static List<List<T>> ConsecutiveTiers<T, TKey>(IEnumerable<T> items, Func<T, TKey> key)
	{
		List<List<T>> tiers = new List<List<T>>();
		foreach (T item in items)
		{
			if (tiers.Count == 0 || !EqualityComparer<TKey>.Default.Equals(key(tiers[^1][0]), key(item)))
			{
				tiers.Add(new List<T>());
			}
			tiers[^1].Add(item);
		}
		return tiers;
	}

	/// <summary>
	/// Same stream as the sequential NOT IN paging: rows in SQL order, skipping ids already taken.
	/// Returns false when the prefetched prefix ran out before <paramref name="need"/> and more rows may exist.
	/// </summary>
	internal static bool TakeFromPrefetch(PrefetchedRows rows, HashSet<int> ids, List<SelectResult> res, int need)
	{
		int added = 0;
		foreach ((int id, SelectResult row) in rows.Rows)
		{
			if (added >= need)
			{
				return true;
			}
			if (ids.Contains(id))
			{
				continue;
			}
			res.Add(row);
			ids.Add(id);
			added++;
		}
		return added >= need || !rows.Truncated;
	}

	/// <summary>One cloned connection per tier — avoids opening dozens of MariaDB sessions per search.</summary>
	internal const int PrefetchDbConnectionsPerTier = 1;

	private static async Task<PrefetchedRows> PrefetchOnConnectionAsync(MySqlConnection db, SearchConfig config, SearchQuery query, string login, bool mustFilter, int limit, CancellationToken ct)
	{
		PrefetchedRows rows = new PrefetchedRows();
		using MySqlCommand cmd = db.CreateCommand();
		cmd.CommandText = BindSearchSql(config, query, "") + $" LIMIT {limit}";
		AddSearchParameters(cmd, config, query, login, mustFilter);
		AddNameTokenParameters(cmd, config, query);
		using MySqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
		int read = 0;
		while (await reader.ReadAsync(ct).ConfigureAwait(false))
		{
			read++;
			SelectResult row = BuildResult(reader, config, query);
			if (row != null)
			{
				rows.Rows.Add((reader.GetInt32(0), row));
			}
		}
		rows.Truncated = read >= limit;
		return rows;
	}

	private static void AddSearchParameters(MySqlCommand cmd, SearchConfig config, SearchQuery query, string login, bool mustFilter)
	{
		string filter = config.SearchQueryType switch
		{
			SearchQueryType.Equal => query.SqlFilter, 
			SearchQueryType.StartsWith => query.SqlFilter + "%", 
			SearchQueryType.Contains => "%" + query.SqlFilter + "%", 
			_ => throw new NotImplementedException($"Type de filtre {config.SearchQueryType} non implémenté"), 
		};
		cmd.Parameters.AddWithValue("@filter", filter);
		cmd.Parameters.AddWithValue("@conseillerid", login);
		cmd.Parameters.AddWithValue("@isAdmin", (!mustFilter) ? 1 : 0);
	}

	private static string BindSearchSql(SearchConfig config, SearchQuery query, string extraWhere)
	{
		return PrepareSearchSql(config.Select, config.PrenomField, config.NomField, query.SqlFilter, config.SearchQueryType, extraWhere);
	}

	private static void AddNameTokenParameters(MySqlCommand cmd, SearchConfig config, SearchQuery query)
	{
		foreach (KeyValuePair<string, string> pair in SearchNameMatch.Parameters(config.PrenomField, config.NomField, query.SqlFilter, config.SearchQueryType))
		{
			cmd.Parameters.AddWithValue(pair.Key, pair.Value);
		}
	}

	internal static string PrepareSearchSql(string select, string prenomField, string nomField, string sqlFilter, SearchQueryType type, string extraWhere)
	{
		string name = SearchNameMatch.SqlOrClause(prenomField, nomField, sqlFilter, type);
		return select.Replace("*namewhere*", name).Replace("*extrawhere*", extraWhere ?? "");
	}

	internal static string PrepareCategorySql(string categoryId, string sqlFilter, string extraWhere)
	{
		SearchConfig config = _configs.First((SearchConfig c) => c.CategoryId == categoryId);
		return PrepareSearchSql(config.Select, config.PrenomField, config.NomField, sqlFilter, config.SearchQueryType, extraWhere);
	}

	internal static string[] NameParameterValues(string categoryId, string sqlFilter)
	{
		SearchConfig config = _configs.First((SearchConfig c) => c.CategoryId == categoryId);
		return SearchNameMatch.Parameters(config.PrenomField, config.NomField, sqlFilter, config.SearchQueryType).Select((KeyValuePair<string, string> pair) => pair.Value).ToArray();
	}

	internal static bool CategoryMarksInactive(string category)
	{
		return !string.IsNullOrEmpty(category) && category.IndexOf("inacti", StringComparison.OrdinalIgnoreCase) >= 0;
	}

	internal static string InactiveCategoryLabel(string category, bool rowInactive)
	{
		if (rowInactive && !CategoryMarksInactive(category))
		{
			return category + " inactif";
		}
		return category;
	}

	internal static bool IsInactiveFlag(object value)
	{
		if (value == null || value is DBNull)
		{
			return false;
		}
		if (value is bool flag)
		{
			return flag;
		}
		try
		{
			return Convert.ToInt32(value, CultureInfo.InvariantCulture) != 0;
		}
		catch (Exception)
		{
			return false;
		}
	}

	internal static string SelectSql(string categoryId)
	{
		SearchConfig config = _configs.FirstOrDefault((SearchConfig c) => c.CategoryId == categoryId);
		return config?.Select;
	}

	internal static int InactiveFieldIndexOf(string categoryId)
	{
		return _configs.First((SearchConfig c) => c.CategoryId == categoryId).InactiveFieldIndex;
	}

	private static bool ReaderInactive(MySqlDataReader reader, int index)
	{
		if (index < 0 || reader.IsDBNull(index))
		{
			return false;
		}
		return IsInactiveFlag(reader.GetValue(index));
	}

	internal static bool KeepSearchHit(bool hasAccess)
	{
		return hasAccess;
	}

	private static SelectResult BuildResult(MySqlDataReader reader, SearchConfig config, SearchQuery query)
	{
		bool hasAccess = config.HasAccessFieldIndex <= 0 || reader.GetBoolean(config.HasAccessFieldIndex);
		if (!KeepSearchHit(hasAccess))
		{
			return null;
		}
		bool rowInactive = ReaderInactive(reader, config.InactiveFieldIndex);
		string url = config.Url.Eval(reader);
		return new SelectResult
		{
			CategoryId = config.CategoryId,
			Category = InactiveCategoryLabel(config.Category, rowInactive),
			Color = config.Color,
			Id = reader.GetInt32(0),
			Description = config.Output.Eval(reader, query, config.SearchQueryType),
			Url = (hasAccess ? url : "#"),
			Url2 = (hasAccess ? GetRightUrl(url) : "#"),
			Inactive = rowInactive || CategoryMarksInactive(config.Category)
		};
	}

	private IEnumerable<SelectResult> Search(MySqlConnection connection, SearchConfig config, SearchQuery query, string login, SearchStore store, bool mustFilter, int max)
	{
		HashSet<int> ids = store.Ids(config.TableName);
		bool again = true;
		List<SelectResult> res = new List<SelectResult>();
		int pageSize = Math.Max(max, 15);
		while (again)
		{
			again = false;
			string extraWhere = (ids.Count != 0) ? $" AND {config.IdField} NOT IN ({string.Join(", ", ids)} )" : "";
			string sql = BindSearchSql(config, query, extraWhere) + $" LIMIT {pageSize}";
			int read = 0;
			using (MySqlCommand cmd = connection.CreateCommand())
			{
				cmd.CommandText = sql;
				AddSearchParameters(cmd, config, query, login, mustFilter);
				AddNameTokenParameters(cmd, config, query);
				query.Cancellation.ThrowIfCancellationRequested();
				using CancellationTokenRegistration cancel = query.Cancellation.Register(cmd.Cancel);
				using MySqlDataReader reader = cmd.ExecuteReader();
				while (reader.Read())
				{
					read++;
					int id = reader.GetInt32(0);
					if (!ids.Contains(id))
					{
						ids.Add(id);
						SelectResult row = BuildResult(reader, config, query);
						if (row != null)
						{
							res.Add(row);
							if (res.Count == max)
							{
								break;
							}
						}
					}
				}
			}
			if (read == pageSize && res.Count < max)
			{
				again = true;
			}
		}
		return res;
	}

	public static string GetRightUrl(string url)
	{
		if (string.IsNullOrWhiteSpace(url))
		{
			return url;
		}
		Match m = rgx_urlPage.Match(url);
		if (m.Success)
		{
			url = "https://perle-rare.info/#/view/page/" + m.Groups["page"].Value;
			if (m.Groups["extra"].Success)
			{
				url = url + "&" + m.Groups["extra"].Value.Replace("=", "%3D");
			}
		}
		return url;
	}

	public void ClearCache()
	{
		lock (this)
		{
			foreach (SearchConfig c in _configs)
			{
				c.Color = null;
			}
		}
	}
}
