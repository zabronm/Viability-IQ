namespace ViabilityIQ.Shared.SharedModels;

public sealed class EmailReportRequest
{
    public string RecipientAddress { get; set; } = string.Empty;
    public string SubjectTitle { get; set; } = string.Empty;
    public string MessageBodyText { get; set; } = string.Empty;
    public EmailSenderProfile SenderProfile { get; set; } = EmailSenderProfile.General;
    public byte[]? AttachmentBytes { get; set; }
    public string AttachmentName { get; set; } = "Report_Export.xlsx";
    public string AttachmentContentType { get; set; } =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public string AttachmentFormat { get; set; } = "Excel";
    public IReadOnlyList<EmailReportAttachment> Attachments { get; set; } = [];
}

public enum EmailSenderProfile
{
    General,
    Admin,
    Support
}

public sealed record EmailReportAttachment(
    string FileName,
    string ContentType,
    byte[] Content);

public sealed record EmailDeliveryResult(
    bool Succeeded, string Reference, string? ErrorCategory, string? ErrorMessage);
