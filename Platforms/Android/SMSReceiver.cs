using Android.App;
using Android.Content;
using Android.Runtime;
using SMSForwarder.Services;
using AndroidSmsMessage = Android.Telephony.SmsMessage;

[assembly: UsesPermission(Android.Manifest.Permission.ReceiveSms)]
[assembly: UsesPermission(Android.Manifest.Permission.SendSms)]
[assembly: UsesPermission(Android.Manifest.Permission.ReadSms)]
namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Camino de entrada cuando la app NO es la de SMS por defecto: broadcast SMS_RECEIVED.
    /// Si la app SI es la predeterminada, este receptor se inhibe porque el sistema entrega
    /// el mensaje via SMS_DELIVER a <see cref="SmsDeliverReceiver"/> (evita doble reenvio).
    /// Juntar los trozos, avisar y reenviar viven en <see cref="IncomingSms"/> y
    /// <see cref="ForwardingService"/>; aqui solo se leen los PDU.
    /// </summary>
    [Register("com.socratic.smsforwarder.SMSReceiver")]
    [BroadcastReceiver(
        Enabled = true,
        Exported = true,
        Label = "SMS Receiver",
        Name = "com.socratic.smsforwarder.SMSReceiver")]
    [IntentFilter(
        new[] { "android.provider.Telephony.SMS_RECEIVED" },
        Categories = new[] { "android.intent.category.DEFAULT" },
        Priority = (int)IntentFilterPriority.HighPriority)]
    public class SmsReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (context == null || intent?.Action != "android.provider.Telephony.SMS_RECEIVED")
                return;

            // Si somos la app de SMS por defecto, SMS_DELIVER se encarga: no duplicar.
            IncomingSms.OnReceived(() => MessageStore.IsAppDefault(context), () => ReadPdus(intent),
                notify: (s, b) => Notifier.NotifyIncoming(context, s, b),
                forward: (s, b) => ForwardingCore.Forward(context, s, b));
        }

        /// <summary>Los trozos del mensaje (multiparte); null si el broadcast no trae PDU legibles.</summary>
        private static IReadOnlyList<SmsPart?>? ReadPdus(Intent intent)
        {
            var bundle = intent.Extras;
            var pdusObj = bundle?.Get("pdus");
            if (pdusObj == null) return null;

            // Conversion de Java (array de Java a array de .NET), no una prueba de tipo: un «is» daria
            // siempre false y no se reenviaria nada.
            Java.Lang.Object[]? pdus;
            try { pdus = (Java.Lang.Object[]?)pdusObj; }
            catch { return null; }
            if (pdus == null) return null;

            var format = bundle!.GetString("format") ?? "3gpp";
            return pdus.Select(pdu => Read(pdu, format)).ToList();
        }

        /// <summary>Un PDU leido; null si no se pudo (se salta, como antes).</summary>
        private static SmsPart? Read(Java.Lang.Object pdu, string format)
        {
            try
            {
                var bytes = (byte[])pdu;
                AndroidSmsMessage? sms;
#pragma warning disable CS0618
                try { sms = AndroidSmsMessage.CreateFromPdu(bytes, format); }
                catch { sms = AndroidSmsMessage.CreateFromPdu(bytes); }
#pragma warning restore CS0618
                return sms == null ? null : new SmsPart(sms.OriginatingAddress, sms.MessageBody);
            }
            catch { return null; }
        }
    }
}
