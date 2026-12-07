namespace SMSForwarder.Services
{
    /// <summary>Lo que el arranque pide a Android (lo pone MainActivity; en las pruebas, un doble).</summary>
    public interface IStartupHost
    {
        bool CanBeDefault { get; }
        bool IsDefault { get; }
        Task RequestDefaultAsync();
        int SdkInt { get; }
        Task RequestNotificationsAsync();
        Task<PermissionStatus> RequestReceiveSmsAsync();
        Task<PermissionStatus> RequestSendSmsAsync();
    }

    /// <summary>
    /// El orden de lo que se pide al abrir la app. Politica de Play para apps que son gestor por
    /// defecto: el dialogo de "app de SMS predeterminada" tiene que salir ANTES que cualquier permiso
    /// en tiempo de ejecucion (siendo la app por defecto, Android concede los de SMS sin preguntar).
    /// Despues, el de notificaciones (Android 13+, no bloquea) y los de SMS. Un fallo en un paso no
    /// impide los siguientes.
    /// El receptor de SMS_RECEIVED es el del manifiesto (SmsReceiver) y basta: hasta la 2026.12.06
    /// la actividad registraba otro igual al conceder los permisos y, con la app abierta y sin ser la
    /// predeterminada, cada SMS daba dos avisos.
    /// </summary>
    public static class StartupFlow
    {
        /// <summary>
        /// Al acabar el arranque con los permisos de SMS concedidos. El buzon lo escucha: se abre a la
        /// vez que el arranque y, si pidio su permiso mientras salian los dialogos del arranque, se
        /// quedaba vacio hasta pulsar Actualizar (2026-11-27, tras rechazar el rol).
        /// </summary>
        public static event Action? SmsPermissionsGranted;

        public static async Task<bool> RunAsync(IStartupHost host, Action<string>? log = null)
        {
            log ??= Console.WriteLine;

            try
            {
                if (host.CanBeDefault && !host.IsDefault)
                    await host.RequestDefaultAsync();
            }
            catch (Exception ex)
            {
                log($"Error al pedir el rol de app de SMS por defecto: {ex.Message}");
            }
            finally
            {
                DefaultRolePrompt.MarkDone();
            }

            try
            {
                if (host.SdkInt >= 33)
                    await host.RequestNotificationsAsync();
            }
            catch (Exception ex)
            {
                log($"Permiso de notificaciones no concedido: {ex.Message}");
            }

            bool granted = await RequestSmsPermissionsAsync(host, log);
            if (granted)
            {
                try { SmsPermissionsGranted?.Invoke(); }
                catch (Exception ex) { log($"Error al avisar de los permisos concedidos: {ex.Message}"); }
            }
            return granted;
        }

        /// <summary>Recibir y despues enviar SMS; false en cuanto uno no se concede.</summary>
        public static async Task<bool> RequestSmsPermissionsAsync(IStartupHost host, Action<string> log)
        {
            try
            {
                if (await host.RequestReceiveSmsAsync() != PermissionStatus.Granted)
                {
                    log("Permiso RECEIVE_SMS no otorgado.");
                    return false;
                }

                if (await host.RequestSendSmsAsync() != PermissionStatus.Granted)
                {
                    log("Permiso SEND_SMS no otorgado.");
                    return false;
                }

                log("Todos los permisos fueron otorgados.");
                return true;
            }
            catch (Exception ex)
            {
                log($"Error al solicitar permisos: {ex.Message}");
                return false;
            }
        }
    }
}
