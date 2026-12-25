namespace PdfTricc.Application.Common.Behaviours;

public sealed class PerformanceBehaviour<TRequest, TResponse>(ILogger<TRequest> logger)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private const long WarningThresholdMilliseconds = 500;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        var response = await next();
        timer.Stop();

        if (timer.ElapsedMilliseconds > WarningThresholdMilliseconds)
        {
            logger.LogWarning("Long running request: {Name} ({Elapsed} ms) {@Request}", typeof(TRequest).Name, timer.ElapsedMilliseconds, request);
        }

        return response;
    }
}
