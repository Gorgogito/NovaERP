namespace NovaERP.BuildingBlocks;

/// <summary>Un comprobante tal como lo piden los registros de ventas y compras. Importes siempre positivos.</summary>
public sealed record RegisterDocument(Guid Id, string DocType, string Series, string Number, DateOnly IssueDate, DateOnly? DueDate, string PartyDocType, string? PartyDocNumber,
    string PartyName, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, string? ModifiedDocType, string? ModifiedSeries, string? ModifiedNumber,
    DateOnly? ModifiedIssueDate, bool Voided, DateOnly? OperationDate = null,
    string Currency = "PEN", decimal ExchangeRate = 1);   // los importes siempre van en soles
