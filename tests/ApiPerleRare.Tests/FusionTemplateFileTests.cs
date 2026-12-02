using System.Text;
using ApiPerleRare.Application.Modeles;
using Xunit;

namespace ApiPerleRare.Tests;

public class FusionTemplateFileTests
{
	[Theory]
	[InlineData("facture Hon.docx|/cp_files/templates_File__58042146.docx", "facture Hon.docx", "cp_files/templates_File__58042146.docx")]
	[InlineData("note HON.docx|/cp_files/templates_File__948741310.docx", "note HON.docx", "cp_files/templates_File__948741310.docx")]
	[InlineData("MRL-E EN.doc|/cp_files/templates_File__1680769722.doc", "MRL-E EN.doc", "cp_files/templates_File__1680769722.doc")]
	public void Parse_keeps_the_label_and_the_cp_files_path(string stored, string label, string path)
	{
		Assert.True(FusionTemplateFile.TryParse(stored, out string parsedLabel, out string relative));
		Assert.Equal(label, parsedLabel);
		Assert.Equal(path, relative);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("facture Hon.docx")]
	[InlineData("|/cp_files/templates_File__1.docx")]
	[InlineData("facture|/cp_files/../secret.docx")]
	[InlineData("facture|/etc/passwd")]
	[InlineData("facture|/cp_files/templates_File__1.php")]
	[InlineData("fa/cture.docx|/cp_files/templates_File__1.docx")]
	public void Parse_rejects_a_path_outside_the_fusion_files(string stored)
	{
		Assert.False(FusionTemplateFile.TryParse(stored, out _, out _));
	}

	[Fact]
	public void Decode_accepts_a_docx_and_a_doc()
	{
		byte[] docx = Encoding.ASCII.GetBytes("PK\u0003\u0004....word/document.xml");
		Assert.True(FusionTemplateFile.TryDecodeWord(System.Convert.ToBase64String(docx), "cp_files/templates_File__1.docx", out byte[] saved, out _));
		Assert.Equal(docx, saved);

		byte[] doc = new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 1, 2, 3, 4 };
		Assert.True(FusionTemplateFile.TryDecodeWord(System.Convert.ToBase64String(doc), "cp_files/templates_File__1.doc", out _, out _));
	}

	[Fact]
	public void Decode_rejects_a_pdf_an_empty_file_and_a_docx_without_word()
	{
		byte[] pdf = Encoding.ASCII.GetBytes("%PDF-1.4");
		Assert.False(FusionTemplateFile.TryDecodeWord(System.Convert.ToBase64String(pdf), "cp_files/templates_File__14.docx", out _, out string error));
		Assert.Equal("Le fichier doit être un document Word", error);
		Assert.False(FusionTemplateFile.TryDecodeWord("", "cp_files/templates_File__14.docx", out _, out error));
		Assert.Equal("Fichier vide", error);
		byte[] zip = Encoding.ASCII.GetBytes("PK\u0003\u0004not-a-document");
		Assert.False(FusionTemplateFile.TryDecodeWord(System.Convert.ToBase64String(zip), "cp_files/templates_File__26.docx", out _, out _));
		Assert.False(FusionTemplateFile.TryDecodeWord(System.Convert.ToBase64String(pdf), "cp_files/templates_File__30.doc", out _, out _));
	}
}
