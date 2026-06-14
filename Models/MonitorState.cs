namespace MonitorPapa.Api.Models;

public class MonitorState
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public OximetroState Oximetro { get; set; } = new();
    public Wt901State Wt901 { get; set; } = new();

    public bool AlertaSpo2Baja =>
        Oximetro.Spo2.HasValue && Oximetro.Spo2.Value < 90;

    public bool AlertaSupino =>
        Wt901.Posicion == "BOCA_ARRIBA";

    public bool SinSenalOximetro =>
        Oximetro.UltimaLectura == null ||
        DateTime.Now.Subtract(Oximetro.UltimaLectura.Value).TotalSeconds > 30;

    public bool DatosOximetroVigentes =>
    Oximetro.UltimaLectura != null &&
    DateTime.Now.Subtract(Oximetro.UltimaLectura.Value).TotalSeconds <= 30;

    public int? SegundosUltimaLecturaOximetro =>
    Oximetro.UltimaLectura == null
        ? null
        : (int)DateTime.Now.Subtract(
            Oximetro.UltimaLectura.Value).TotalSeconds;


    public bool SinSenalWt901 =>
        Wt901.UltimaLectura == null ||
        DateTime.Now.Subtract(Wt901.UltimaLectura.Value).TotalSeconds > 30;

    public bool DatosWt901Vigentes =>
    Wt901.UltimaLectura != null &&
    DateTime.Now.Subtract(Wt901.UltimaLectura.Value).TotalSeconds <= 30;

    public int? SegundosUltimaLecturaWt901 =>
    Wt901.UltimaLectura == null
        ? null
        : (int)DateTime.Now.Subtract(
            Wt901.UltimaLectura.Value).TotalSeconds;
    public bool AlertaGeneral =>
    NivelAlerta != "OK";
    public string NivelAlerta
    {
        get
        {
            if (SinSenalOximetro)
                return "SIN_OXIMETRO";

            if (Oximetro.Spo2 <= 85)
                return "SPO2_CRITICA";

            if (Oximetro.Spo2 <= 89)
                return "SPO2_ALERTA";

            if (Oximetro.Spo2 <= 93)
                return "SPO2_PRECAUCION";

            if (AlertaSupino)
                return "SUPINO";

            if (SinSenalWt901)
                return "SIN_WT901";

            return "OK";
        }
    }
}