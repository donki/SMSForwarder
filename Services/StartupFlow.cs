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

        /// <summary>Registra el receptor de SMS_RECEIVED de la actividad.</summary>
        void RegisterSmsReceiver();
    }

    /// <summary>
    /// El orden de lo que se pide al abrir la app. Politica de Play para apps que son gestor por
    /// defecto: el dialogo de "app de SMS predeterminada" tiene que salir ANTES que cualquier permiso
    /// en tiempo de ejecucion (siendo la app por defecto, Android concede los de SMS sin preguntar).
    /// Despues, el de notificaciones (Android 13+, no bloquea) y los de SMS; el receptor solo se
    /// registra si se conceden. Un fallo en un paso no impide los siguientes.
    /// </summary>
    public static class StartupFlow
    {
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
                try
                {
                    host.RegisterSmsReceiver();
                    log("SmsReceiver registrado correctamente.");
                }
                catch (Exception ex)
                {
                    log($"Error al registrar SmsReceiver: {ex.Message}");
                }
            }
            else
            {
                log("No se registró SmsReceiver por falta de permisos.");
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
