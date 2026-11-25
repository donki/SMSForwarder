using Android.App;
using Android.Content;
using Android.Runtime;
using SMSForwarder.Services;
using AndroidTelephony = Android.Provider.Telephony;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Receptor SMS_DELIVER: el sistema SOLO lo entrega a la app de SMS por defecto.
    /// Es uno de los 4 componentes obligatorios para poder ser la app predeterminada.
    /// Como app por defecto somos responsables de PERSISTIR el mensaje en el proveedor
    /// del sistema (buzon de entrada) para que el usuario no lo pierda, ademas de reenviarlo.
    /// Los pasos (guardar, avisar, reenviar, cada uno por su lado) viven en <see cref="IncomingSms"/>.
    /// </summary>
    [Register("com.socratic.smsforwarder.SmsDeliverReceiver")]
    [BroadcastReceiver(
        Enabled = true,
        Exported = true,
        Label = "SMS Deliver",
        Permission = "android.permission.BROADCAST_SMS")]
    [IntentFilter(new[] { "android.provider.Telephony.SMS_DELIVER" })]
    public class SmsDeliverReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            try
            {
                if (context == null || intent == null ||
                    intent.Action != "android.provider.Telephony.SMS_DELIVER")
                    return;

                var msgs = AndroidTelephony.Sms.Intents.GetMessagesFromIntent(intent);
                if (msgs == null || msgs.Length == 0) return;

                var parts = msgs.Select(m => m == null ? (SmsPart?)null : new SmsPart(m.OriginatingAddress, m.MessageBody, m.TimestampMillis)).ToList();
                var (sender, text, ts) = IncomingSms.FromDelivered(parts);

                IncomingSms.Handle("SmsDeliver", sender, text, ts,
                    persist: (s, b, t) => MessageStore.PersistInbox(context, s, b, t),
                    notify: (s, b) => Notifier.NotifyIncoming(context, s, b),
                    forward: (s, b) => ForwardingCore.Forward(context, s, b));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SmsDeliver] Error: {ex.Message}");
            }
        }
    }
}
