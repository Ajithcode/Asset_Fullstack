using A360.Email;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace A360.Financial.Api.Reports;

public interface IFinancialReportMailer
{
    /// <summary>Null when emails can be sent; otherwise what is missing.</summary>
    string? Problem { get; }

    Task SendAsync(IReadOnlyCollection<string> recipients, string subject, string text, ReportFile file, CancellationToken cancellationToken);
}

public sealed class FinancialReportMailer(IConfiguration configuration) : IFinancialReportMailer
{
    private readonly SmtpSettings _settings = configuration.GetSection(SmtpSettings.SectionName).Get<SmtpSettings>() ?? new SmtpSettings();

    public string? Problem
    {
        get
        {
            try
            {
                _settings.Validate();
                return null;
            }
            catch (InvalidOperationException exception)
            {
                return $"Email is not set up for the Financial service: {exception.Message}";
            }
        }
    }

    public async Task SendAsync(IReadOnlyCollection<string> recipients, string subject, string text, ReportFile file, CancellationToken cancellationToken)
    {
        if (Problem is { } problem) throw new InvalidOperationException(problem);
        var message = new MimeMessage { Subject = subject };
        message.From.Add(new MailboxAddress(_settings.FromName, _settings.FromAddress));
        message.To.AddRange(recipients.Select(MailboxAddress.Parse));
        var body = new BodyBuilder { TextBody = text };
        body.Attachments.Add(file.FileName, file.Content, ContentType.Parse(file.ContentType));
        message.Body = body.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync(_settings.Host, _settings.Port, SecureSocketOptions.StartTlsWhenAvailable, cancellationToken);
        await client.AuthenticateAsync(_settings.Username, _settings.Password, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
