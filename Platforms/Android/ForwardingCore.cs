using Android.App;
using Android.Content;
using SMSForwarder.Models;
using SMSForwarder.Services;
using AndroidSmsManager = Android.Telephony.SmsManager;
using Application = Android.App.Application;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Nucleo de reenvio compartido por los dos caminos de entrada de SMS:
    ///  - <see cref="SmsReceiver"/> (broadcast SMS_RECEIVED) cuando la app NO es la de SMS por defecto.
    ///  - <see cref="SmsDeliverReceiver"/> (broadcast SMS_DELIVER) cuando SI es la app por defecto.
    /// La orquestacion (duplicados, destinos, reglas, registro) vive en <see cref="ForwardingService"/>,
    /// con sus pruebas; aqui solo quedan las preferencias nativas y el SmsManager.
    /// </summary>
    public static class ForwardingCore
    {
        public static void Forward(Context context, string sender, string messageBody) =>
            ForwardingService.Forward(new Port(context), sender, messageBody, DateTime.Now);

        private sealed class Port(Context context) : IForwardingPort
        {
            public bool TryReadDestinations(out string? destinationsJson, out string? phonesJson)
            {
                var prefs = context.GetSharedPreferences($"{context.PackageName}_preferences", FileCreationMode.Private);
                destinationsJson = prefs?.GetString(ForwardDestinations.DestinationsKey, null);
                phonesJson = prefs?.GetString(ForwardDestinations.PhonesKey, null);
                return prefs != null;
            }

            public void Send(string phone, string message) =>
                SmsSending.SendForward(Transport.Open, phone, message, ForwardingService.SafeLog);
        }

        /// <summary>SmsManager, con un aviso SMS_SENT por cada SMS que sale.</summary>
        private sealed class Transport(AndroidSmsManager sms) : IForwardTransport
        {
#pragma warning disable CS0618
            public static IForwardTransport? Open() => AndroidSmsManager.Default is { } sms ? new Transport(sms) : null;
#pragma warning restore CS0618
            public void SendText(string phone, string message) => sms.SendTextMessage(phone, null, message, SentIntent(0), null);
            public IList<string>? Divide(string message) => sms.DivideMessage(message);
            public void SendParts(string phone, IList<string> parts) =>
                sms.SendMultipartTextMessage(phone, null, parts, Enumerable.Range(0, parts.Count).Select(i => SentIntent(i)!).ToList(), null);
            public void Dispose() => sms.Dispose();

            private static PendingIntent? SentIntent(int requestCode) => PendingIntent.GetBroadcast(
                Application.Context, requestCode, new Intent("SMS_SENT"), PendingIntentFlags.OneShot | PendingIntentFlags.Immutable);
        }
    }
}
