using ApiPerleRare.Application.Transactions;
using Xunit;

namespace ApiPerleRare.Tests;

public class TransactionVentesTests
{
	[Fact]
	public void Listed_sale_is_an_apartment_or_house_of_at_least_1000_euros()
	{
		Assert.True(TransactionVentesLogic.IsListedSale("Vente", "Appartement", 1000m));
		Assert.True(TransactionVentesLogic.IsListedSale("Vente en l'état futur d'achèvement", "maison", 250000m));
		Assert.False(TransactionVentesLogic.IsListedSale("Vente", "Appartement", 999m));
		Assert.False(TransactionVentesLogic.IsListedSale("Echange", "Appartement", 200000m));
		Assert.False(TransactionVentesLogic.IsListedSale("Vente", "Dépendance", 5000m));
		Assert.False(TransactionVentesLogic.IsListedSale(null, "Maison", 5000m));
	}
}
