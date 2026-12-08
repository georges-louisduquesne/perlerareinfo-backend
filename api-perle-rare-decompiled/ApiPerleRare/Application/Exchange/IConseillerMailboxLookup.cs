using System.Threading.Tasks;

namespace ApiPerleRare.Application.Exchange;

public interface IConseillerMailboxLookup
{
	Task<ConseillerMailbox> GetByConseillerIdAsync(int conseillerId);

	ConseillerMailbox GetByConseillerId(int conseillerId);

	ConseillerMailbox GetByEmail(string email);

	/// <summary>Boîte du conseiller, ou null si l’adresse est inconnue. Ne lève pas.</summary>
	ConseillerMailbox FindByEmail(string email);

	/// <summary>Boîte dont le nom affiché est « Prénom Nom », ou null.</summary>
	ConseillerMailbox FindByDisplayName(string displayName);
}
