using MonitorPapa.Api.Models;

namespace MonitorPapa.Api.Services;

public class MonitorStateStore
{
    private readonly object _lock = new();
    private readonly MonitorState _state = new();

    public MonitorState GetSnapshot()
    {
        lock (_lock)
        {
            return new MonitorState
            {
                Timestamp = DateTime.Now,
                Oximetro = new OximetroState
                {
                    Conectado = _state.Oximetro.Conectado,
                    Estado = _state.Oximetro.Estado,
                    Spo2 = _state.Oximetro.Spo2,
                    Pulso = _state.Oximetro.Pulso,
                    UltimaLectura = _state.Oximetro.UltimaLectura,
                    Error = _state.Oximetro.Error
                },
                Wt901 = new Wt901State
                {
                    Conectado = _state.Wt901.Conectado,
                    Estado = _state.Wt901.Estado,
                    Posicion = _state.Wt901.Posicion,
                    Pitch = _state.Wt901.Pitch,
                    Roll = _state.Wt901.Roll,
                    Yaw = _state.Wt901.Yaw,
                    UltimaLectura = _state.Wt901.UltimaLectura,
                    Error = _state.Wt901.Error
                }
            };
        }
    }

    public void UpdateOximetro(int spo2, int pulso)
    {
        lock (_lock)
        {
            _state.Oximetro.Conectado = true;
            _state.Oximetro.Spo2 = spo2;
            _state.Oximetro.Pulso = pulso;
            _state.Oximetro.UltimaLectura = DateTime.Now;
            _state.Oximetro.Error = null;

            _state.Oximetro.Estado = spo2 switch
            {
                >= 94 => "OK",
                >= 90 => "PRECAUCION",
                >= 85 => "ALERTA",
                _ => "CRITICO"
            };
        }
    }

    public void UpdateWt901(double pitch, double roll, double yaw)
    {
        lock (_lock)
        {
            _state.Wt901.Conectado = true;
            _state.Wt901.Pitch = pitch;
            _state.Wt901.Roll = roll;
            _state.Wt901.Yaw = yaw;
            _state.Wt901.UltimaLectura = DateTime.Now;
            _state.Wt901.Error = null;
            _state.Wt901.Posicion = CalcularPosicion(pitch, roll);
            _state.Wt901.Estado = "OK";
        }
    }

    public void SetOximetroError(string error)
    {
        lock (_lock)
        {
            _state.Oximetro.Conectado = false;
            _state.Oximetro.Estado = "RECONECTANDO";
            _state.Oximetro.Error = error;
        }
    }

    public void SetWt901Error(string error)
    {
        lock (_lock)
        {
            _state.Wt901.Conectado = false;
            _state.Wt901.Estado = "RECONECTANDO";
            _state.Wt901.Error = error;
        }
    }

    private static string CalcularPosicion(double pitch, double roll)
    {
        // De pie / sentado / levantado al baño
        if (roll >= 55 && roll <= 125 && pitch > -45 && pitch < 45)
            return "DE_PIE_O_SENTADO";

        // Boca arriba: roll casi plano, aunque pitch esté algo inclinado
        if (roll > -25 && roll < 25 && pitch > -45 && pitch < 45)
            return "BOCA_ARRIBA";

        // Levemente inclinado izquierda
        if (pitch >= 45 && pitch < 65)
            return "LEVEMENTE_IZQUIERDA";

        // Levemente inclinado derecha
        if (pitch <= -45 && pitch > -65)
            return "LEVEMENTE_DERECHA";

        // Lateral completo izquierda
        if (pitch >= 65)
            return "LATERAL_IZQUIERDO";

        // Lateral completo derecha
        if (pitch <= -65)
            return "LATERAL_DERECHO";

        // Cabeza abajo / postura anómala
        if (roll <= -70 && roll >= -120 && pitch > -45 && pitch < 45)
            return "CABEZA_ABAJO";

        return "INDETERMINADO";
    }

    //private static string CalcularPosicion(double pitch, double roll)
    //{
    //    // De pie
    //    if (roll >= 55 && roll <= 125 && pitch > -35 && pitch < 35)
    //        return "DE_PIE_O_SENTADO";

    //    // Boca arriba
    //    if (pitch > -20 && pitch < 20 &&
    //        roll > -20 && roll < 20)
    //        return "BOCA_ARRIBA";

    //    // Levemente inclinado izquierda
    //    if (pitch >= 35 && pitch < 60)
    //        return "LEVEMENTE_IZQUIERDA";

    //    // Levemente inclinado derecha
    //    if (pitch <= -35 && pitch > -60)
    //        return "LEVEMENTE_DERECHA";

    //    // Lateral completo izquierda
    //    if (pitch >= 60)
    //        return "LATERAL_IZQUIERDO";

    //    // Lateral completo derecha
    //    if (pitch <= -60)
    //        return "LATERAL_DERECHO";

    //    return "INDETERMINADO";
    //}
}