using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ApiPerleRare.Application.Files;
using ApiPerleRare.Application.Modeles;
using ApiPerleRare.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ApiPerleRare.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize(Roles = "Admin")]
public class FusionTemplatesController : ControllerBase
{
	public sealed class FusionTemplateListItem
	{
		public int Id { get; set; }

		public string Name { get; set; }

		public string FileName { get; set; }

		public DateTime UpdatedOn { get; set; }
	}

	public sealed class FusionTemplateUpload
	{
		public string FileContent { get; set; }
	}

	private readonly ApplicationDbContext _context;

	private readonly IFileStorage _storage;

	public FusionTemplatesController(ApplicationDbContext context, IFileStorage storage)
	{
		_context = context;
		_storage = storage;
	}

	[HttpGet]
	public async Task<ActionResult<List<FusionTemplateListItem>>> List()
	{
		List<Templates> rows = await _context.Templates.AsNoTracking()
			.OrderBy((Templates row) => row.Name)
			.ToListAsync();
		List<FusionTemplateListItem> items = new List<FusionTemplateListItem>();
		foreach (Templates row in rows)
		{
			if (!FusionTemplateFile.TryParse(row.File, out string label, out _))
			{
				continue;
			}
			items.Add(new FusionTemplateListItem
			{
				Id = (int)row.Id,
				Name = row.Name,
				FileName = label,
				UpdatedOn = row.Updatedon
			});
		}
		return items;
	}

	[HttpGet("{id:int}/fichier")]
	public async Task<IActionResult> Fichier(int id)
	{
		StoredTemplate stored = await Find(id, track: false);
		if (stored == null || !_storage.Exists(stored.FullPath))
		{
			return NotFound();
		}
		byte[] bytes = _storage.ReadAllBytes(stored.FullPath);
		return File(bytes, FusionTemplateFile.ContentType(stored.RelativePath), stored.Label);
	}

	[HttpPut("{id:int}/fichier")]
	public async Task<IActionResult> Remplacer(int id, [FromBody] FusionTemplateUpload body)
	{
		StoredTemplate stored = await Find(id, track: true);
		if (stored == null)
		{
			return NotFound();
		}
		if (!FusionTemplateFile.TryDecodeWord(body?.FileContent, stored.RelativePath, out byte[] bytes, out string error))
		{
			return BadRequest(error ?? "Fichier illisible");
		}
		_storage.WriteAllBytes(stored.FullPath, bytes);
		stored.Row.Updatedon = DateTime.Now;
		await _context.SaveChangesAsync();
		return Ok(new FusionTemplateListItem
		{
			Id = (int)stored.Row.Id,
			Name = stored.Row.Name,
			FileName = stored.Label,
			UpdatedOn = stored.Row.Updatedon
		});
	}

	private async Task<StoredTemplate> Find(int id, bool track)
	{
		if (id <= 0)
		{
			return null;
		}
		IQueryable<Templates> query = track ? _context.Templates : _context.Templates.AsNoTracking();
		Templates row = await query.FirstOrDefaultAsync((Templates item) => item.Id == (uint)id);
		if (row == null || !FusionTemplateFile.TryParse(row.File, out string label, out string relative))
		{
			return null;
		}
		if (!_storage.TryResolve(relative, out string fullPath, out _))
		{
			return null;
		}
		return new StoredTemplate
		{
			Row = row,
			Label = label,
			RelativePath = relative,
			FullPath = fullPath
		};
	}

	private sealed class StoredTemplate
	{
		public Templates Row { get; set; }

		public string Label { get; set; }

		public string RelativePath { get; set; }

		public string FullPath { get; set; }
	}
}
