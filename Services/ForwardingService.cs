using SMSForwarder.Models;

namespace SMSForwarder.Services
{
    /// <summary>
    /// Lo que el reenvio necesita del dispositivo: leer los destinos guardados y mandar un SMS. En
    /// la app lo pone <c>Platforms/Android/ForwardingCore</c> (preferencias nativas y SmsManager);
    /// en las pruebas, un doble.
    /// </summary>
    public interface IForwardingPort
    {
        /// <summary>
        /// Las dos claves de destinos (<c>destinations</c> y <c>phones</c>). False si no se pudo
        /// llegar a las preferencias.
        /// </summary>
        bool TryReadDestinations(out string? destinationsJson, out string? phonesJson);

        /// <summary>Manda el SMS; si falla, lanza.</summary>
        void Send(string phone, string message);
    }

    /// <summary>
    /// Orquestacion del reenvio que comparten los dos caminos de entrada de SMS (SMS_RECEIVED si la
    /// app no es la predeterminada, SMS_DELIVER si lo es): duplicados, destinos, reglas, envio a
    /// cada numero y registro. Que se reenvia y a quien lo decide <see cref="ForwardingRules"/>.
    /// </summary>
    public static class ForwardingService
    {
        /// <summary>Uno para toda la app: los dos receptores pueden ver el mismo SMS.</summary>
        private static readonly DuplicateFilter Duplicates = new(TimeSpan.FromSeconds(5));

        /// <summary>Donde se escribe el registro; las pruebas lo cambian para leerlo.</summary>
        public static Action<string> Log { get; set; } = DebugLog;

        /// <summary>Resultado de una llamada, para las pruebas y el registro.</summary>
        public sealed record Outcome(ForwardDecision? Decision, int Sent, int Failed, string? Skipped = null);

        public static Outcome Forward(IForwardingPort port, string sender, string messageBody, DateTime now) =>
            Forward(port, sender, messageBody, now, Duplicates);

        internal static Outcome Forward(IForwardingPort port, string sender, string messageBody, DateTime now, DuplicateFilter duplicates)
        {
            // Evita reenvios duplicados en un corto periodo de tiempo (multipart, doble broadcast, etc.)
            if (duplicates.IsDuplicate(sender, messageBody, now))
            {
                SafeLog("Mensaje duplicado detectado, no se reenvia.");
                return new Outcome(null, 0, 0, "duplicate");
            }

            try
            {
                if (string.IsNullOrEmpty(messageBody))
                {
                    SafeLog("Mensaje vacio, no se reenvia");
                    return new Outcome(ForwardDecision.EmptyMessage, 0, 0);
                }

                if (!port.TryReadDestinations(out var destinationsJson, out var phonesJson))
                {
                    SafeLog("Error: No se pudo acceder a las preferencias");
                    return new Outcome(null, 0, 0, "preferences");
                }

                // Los destinos completos (con sus filtros); si solo hay el formato viejo, se leen los numeros.
                var destinations = ForwardDestinations.Parse(destinationsJson, phonesJson);

                // Quien recibe el mensaje, bucles incluidos, lo decide ForwardingRules.
                var (decision, targets) = ForwardingRules.Decide(destinations, sender, messageBody);
                if (decision != ForwardDecision.Forward)
                {
                    SafeLog($"No se reenvia: {decision} ({destinations.Count} destinos configurados, remitente {sender}).");
                    return new Outcome(decision, 0, 0);
                }
                SafeLog($"Procesando reenvio a {targets.Count} de {destinations.Count} numeros");

                var forwardedMessage = ForwardingRules.BuildMessage(sender, messageBody);

                var successCount = 0;
                var errorCount = 0;
                foreach (var phone in targets.Select(d => d.Phone))
                {
                    try
                    {
                        port.Send(phone, forwardedMessage);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        errorCount++;
                        SafeLog($"Error enviando a {phone}: {ex.Message}");
                    }
                }
                SafeLog($"Reenvio completado - Exitos: {successCount}, Errores: {errorCount}");
                return new Outcome(decision, successCount, errorCount);
            }
            catch (Exception ex)
            {
                SafeLog($"Error general en Forward: {ex.Message}");
                return new Outcome(null, 0, 0, "error");
            }
        }

        public static void SafeLog(string message)
        {
            try { Log(message); }
            catch { }
        }

        private static void DebugLog(string message) =>
            System.Diagnostics.Debug.WriteLine($"[Forwarding] {DateTime.Now:HH:mm:ss}: {message}");
    }
}
