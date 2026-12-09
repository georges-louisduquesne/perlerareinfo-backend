using System;

namespace ApiPerleRare.Application.Transactions;

/// <summary>
/// Ventes réalisées à hachurer sur la carte : appartement ou maison, au moins 1 000 €.
/// </summary>
public static class TransactionVentesLogic
{
	public const decimal MinPrice = 1000m;

	public static bool IsListedSale(string nature, string typeBien, decimal prix)
	{
		if (prix < MinPrice)
		{
			return false;
		}
		if (string.IsNullOrWhiteSpace(nature)
			|| !nature.Trim().StartsWith("Vente", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		string type = (typeBien ?? string.Empty).Trim();
		return type.Equals("Appartement", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("Maison", StringComparison.OrdinalIgnoreCase);
	}
}
