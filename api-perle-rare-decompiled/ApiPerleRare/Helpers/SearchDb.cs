using MySqlConnector;

namespace ApiPerleRare.Helpers;

/// <summary>
/// Pool séparé du moteur de recherche. Il n'attend pas qu'une connexion
/// de l'accueil se libère.
/// </summary>
public sealed class SearchDb
{
	public SearchDb(string connectionString)
	{
		ConnectionString = connectionString ?? "";
	}

	public string ConnectionString { get; }

	public MySqlConnection OpenNew()
	{
		return new MySqlConnection(ConnectionString);
	}
}
