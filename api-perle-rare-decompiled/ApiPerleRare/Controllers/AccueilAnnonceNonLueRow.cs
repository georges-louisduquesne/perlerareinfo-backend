using System;

namespace ApiPerleRare.Controllers;

/// <summary>Pastille d'annonces non lues d'un contact de l'accueil.</summary>
public sealed class AccueilAnnonceNonLueRow
{
	public uint CRefContact { get; set; }

	public int Nb { get; set; }

	public DateTime? Date { get; set; }
}
