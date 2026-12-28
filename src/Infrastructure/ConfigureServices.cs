namespace Microsoft.Extensions.DependencyInjection;

public static class ConfigureServices
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IDateTime, DateTimeService>();        services.AddSingleton<IPdfEngine, PdfTricc.Infrastructure.Pdf.PdfiumEngine>();

        services.AddSingleton<IOcrEngine, PdfTricc.Infrastructure.Ocr.TesseractOcr>();

        return services;
    }
}
