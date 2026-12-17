namespace ERP.Modules.Finance.Services;

/// <summary>
/// Renders a stored invoice as a printable PDF (Stage 27). The document is
/// built from the immutable invoice snapshot, so generating it never changes
/// the invoice and repeated downloads produce the same content.
/// </summary>
public interface IPdfInvoiceService
{
    /// <summary>
    /// Generates the invoice PDF. The document contains the invoice number,
    /// status and dates, the customer, every line item and the totals.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The invoice does not exist.</exception>
    Task<byte[]> GenerateInvoicePdfAsync(int invoiceId, CancellationToken cancellationToken = default);
}
