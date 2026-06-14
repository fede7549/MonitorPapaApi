namespace MonitorPapa.Api.Services;

public class Wt901Worker : BackgroundService
{
    private readonly MonitorStateStore _store;
    private readonly ILogger<Wt901Worker> _logger;
    private readonly Random _random = new();

    public Wt901Worker(
        MonitorStateStore store,
        ILogger<Wt901Worker> logger)
    {
        _store = store;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Wt901Worker iniciado");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Simulación por ahora.
                // Después aquí va conexión real al WT901.
                double pitch = _random.NextDouble() * 20 - 10;
                double roll = _random.Next(-85, 85);
                double yaw = _random.NextDouble() * 360;

                _store.UpdateWt901(pitch, roll, yaw);

                await Task.Delay(1000, stoppingToken);
            }
            catch (Exception ex)
            {
                _store.SetWt901Error(ex.Message);
                _logger.LogError(ex, "Error en Wt901Worker");

                await Task.Delay(3000, stoppingToken);
            }
        }
    }
}