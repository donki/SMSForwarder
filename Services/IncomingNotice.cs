namespace SMSForwarder.Services
{
    /// <summary>Las notificaciones del sistema (NotificationManager en Android).</summary>
    public interface INotificationPort
    {
        /// <summary>Crea el canal si aun no existe (Android 8+).</summary>
        void EnsureChannel(string id, string name, string description);

        /// <summary>Publica el aviso; al tocarlo se abre la app.</summary>
        void Post(int id, string channelId, string title, string body);
    }

    /// <summary>
    /// El aviso de SMS nuevo, tanto si la app es la de SMS por defecto (SMS_DELIVER) como si no
    /// (SMS_RECEIVED). Requiere POST_NOTIFICATIONS en Android 13+; si el usuario no lo concede,
    /// simplemente no se muestra (no falla).
    /// </summary>
    public static class IncomingNotice
    {
        public const string ChannelId = "sms_incoming";
        public const string ChannelName = "SMS recibidos";
        public const string ChannelDescription = "Avisos de nuevos SMS recibidos";

        private static int _next = 2000;

        /// <summary>El remitente, o «Nuevo SMS» si no lo hay.</summary>
        public static string Title(string? sender) => string.IsNullOrWhiteSpace(sender) ? "Nuevo SMS" : sender;

        /// <summary>
        /// Muestra el aviso con un id nuevo cada vez (no se pisan). False si no hay gestor de
        /// notificaciones (<paramref name="open"/> da null) o si falla.
        /// </summary>
        public static bool Show(Func<INotificationPort?> open, string sender, string body, Action<string>? log = null)
        {
            try
            {
                var port = open();
                if (port == null) return false;
                port.EnsureChannel(ChannelId, ChannelName, ChannelDescription);
                port.Post(Interlocked.Increment(ref _next) - 1, ChannelId, Title(sender), body);
                return true;
            }
            catch (Exception ex)
            {
                SmsProvider.Log(log, $"[Notifier] {ex.Message}");
                return false;
            }
        }
    }
}
