namespace TrustSign.Application.Modules.Notifications;

/// <summary>File đính kèm email, giữ trong bộ nhớ (hợp đồng PDF tối đa vài MB).</summary>
public sealed record EmailAttachment(string FileName, byte[] Content, string ContentType);

public sealed record EmailMessage(string To, string Subject, string HtmlBody, EmailAttachment? Attachment = null);
