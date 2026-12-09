using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace ApiPerleRare.Controllers;

[DataContract]
public class UnreadEmailsResponse
{
	[DataMember]
	public List<UnreadEmailItem> Items { get; set; } = new List<UnreadEmailItem>();

	[DataMember(EmitDefaultValue = false)]
	public string Error { get; set; }
}

[DataContract]
public class UnreadEmailItem
{
	[DataMember]
	public string Id { get; set; }

	[DataMember]
	public DateTime ReceivedAt { get; set; }

	[DataMember]
	public string Subject { get; set; }

	[DataMember]
	public string Preview { get; set; }

	[DataMember]
	public bool HasAttachment { get; set; }
}

[DataContract]
public class UnreadEmailDetailResponse
{
	[DataMember]
	public string Id { get; set; }

	[DataMember]
	public DateTime ReceivedAt { get; set; }

	[DataMember]
	public string Subject { get; set; }

	[DataMember]
	public string From { get; set; }

	[DataMember]
	public string To { get; set; }

	[DataMember]
	public string Cc { get; set; }

	[DataMember]
	public string Body { get; set; }

	[DataMember]
	public bool IsHtml { get; set; }

	[DataMember]
	public List<UnreadEmailAttachment> Attachments { get; set; } = new List<UnreadEmailAttachment>();

	[DataMember(EmitDefaultValue = false)]
	public string Error { get; set; }
}

[DataContract]
public class UnreadEmailAttachment
{
	[DataMember]
	public string Name { get; set; }

	[DataMember]
	public string ContentType { get; set; }

	[DataMember]
	public int Size { get; set; }

	[DataMember]
	public string ContentBase64 { get; set; }

	[DataMember]
	public bool TooLarge { get; set; }
}
