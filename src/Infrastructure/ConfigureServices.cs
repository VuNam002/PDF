namespace Microsoft.Extensions.DependencyInjection;

public static class ConfigureServices
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IDateTime, DateTimeService>();        services.AddSingleton<IPdfEngine, PdfTricc.Infrastructure.Pdf.PdfiumEngine>();

        services.AddSingleton<IOcrEngine, PdfTricc.Infrastructure.Ocr.TesseractOcr>();

        services.AddSingleton<PdfTricc.Infrastructure.Ai.Bridge.ToolBridge>();

        services.AddSingleton<PdfTricc.Application.Common.Ai.IChatModelFactory, PdfTricc.Infrastructure.Ai.ChatModelFactory>();

        services.AddSingleton<PdfTricc.Application.Common.Ai.IMcpHost, PdfTricc.Infrastructure.Ai.Mcp.McpHost>();

        return services;
    }
}
