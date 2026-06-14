namespace MonitorPapa.Api.Models;

public class Wt901State
{
    public bool Conectado { get; set; }
    public string Estado { get; set; } = "SIN_DATOS";
    public string? Posicion { get; set; }
    public double? Pitch { get; set; }
    public double? Roll { get; set; }
    public double? Yaw { get; set; }
    public DateTime? UltimaLectura { get; set; }
    public string? Error { get; set; }
}