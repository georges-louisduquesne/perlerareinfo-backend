using System.Threading;
using System.Threading.Tasks;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;

namespace ApiPerleRare.Application.Contacts;

public static class ContactReadLookup
{
	public static async Task<bool> MayReadAsync(
		ApplicationDbContext db,
		bool applyFilter,
		string userLogin,
		uint? contactId,
		CancellationToken cancellationToken = default)
	{
		if (!applyFilter || contactId == null || contactId.Value == 0)
		{
			return ContactReadAccess.AllowsLinkedContact(applyFilter, userLogin, contactId, null);
		}
		ContactsRecherche contact = await db.ContactsRecherche.AsNoTracking()
			.FirstOrDefaultAsync((ContactsRecherche c) => c.CRefContact == contactId.Value, cancellationToken);
		return ContactReadAccess.AllowsLinkedContact(applyFilter, userLogin, contactId, contact);
	}
}
