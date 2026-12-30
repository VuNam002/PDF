namespace PdfTricc.Infrastructure.Ai;

/// <summary>Một hạn mức của tài khoản AI. <paramref name="Used"/> là phần đã dùng, từ 0 đến 1; <paramref name="Resets"/> là lúc hạn mức đầy lại.</summary>
public sealed record QuotaLimit(string Name, double Used, DateTimeOffset? Resets);
