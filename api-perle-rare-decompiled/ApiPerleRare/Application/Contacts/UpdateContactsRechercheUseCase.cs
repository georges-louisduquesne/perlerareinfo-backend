using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Application.Abstractions;
using ApiPerleRare.Application.Mail;
using ApiPerleRare.Helpers;
using ApiPerleRare.Models;
using Microsoft.EntityFrameworkCore;

namespace ApiPerleRare.Application.Contacts;

public sealed class UpdateContactsRechercheUseCase : IUpdateContactsRechercheUseCase
{
	private readonly IApplicationDbContext _context;

	private readonly IMailOutbox _mailOutbox;

	public UpdateContactsRechercheUseCase(IApplicationDbContext context, IMailOutbox mailOutbox)
	{
		_context = context;
		_mailOutbox = mailOutbox;
		ContactsRecherchePhpConfig.EnsureRegistered();
	}

	public async Task<UpdateContactsRechercheStatus> Execute(uint id, ContactsRecherche contactsRecherche)
	{
		ContactsRecherchePhpConfig.EnsureRegistered();
		if (id != contactsRecherche.CRefContact)
		{
			return UpdateContactsRechercheStatus.IdMismatch;
		}
		EFHelper<ContactsRecherche>.ConvertPhpSerializedToPhp(contactsRecherche);
		ContactsRecherche before = await _context.ContactsRecherche.AsNoTracking().FirstOrDefaultAsync((ContactsRecherche c) => c.CRefContact == id);
		_context.Entry(contactsRecherche).State = EntityState.Modified;
		try
		{
			await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx = await _context.Database.BeginTransactionAsync();
			await _context.SaveChangesAsync();
			await _mailOutbox.EnqueueMandatAsync(before, contactsRecherche);
			await tx.CommitAsync();
		}
		catch (DbUpdateConcurrencyException)
		{
			if (!ContactsRechercheExists(id))
			{
				return UpdateContactsRechercheStatus.NotFound;
			}
			throw;
		}
		return UpdateContactsRechercheStatus.Ok;
	}

	private bool ContactsRechercheExists(uint id)
	{
		return _context.ContactsRecherche.Any((ContactsRecherche e) => e.CRefContact == id);
	}
}
