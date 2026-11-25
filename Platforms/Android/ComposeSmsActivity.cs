using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using SMSForwarder.Services;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Punto de entrada de "enviar mensaje" desde otras apps y desde el sistema: responde a
    /// SENDTO/VIEW/SEND sobre los esquemas sms/smsto/mms/mmsto. Es uno de los cuatro componentes
    /// obligatorios para poder ser la app de SMS por defecto.
    ///
    /// Extrae el destinatario y el texto del intent (las reglas, en <see cref="ComposeRequest"/>) y
    /// abre la pantalla de redaccion de la app (<c>ComposePage</c>) con ambos campos rellenos, via
    /// <see cref="PendingCompose"/>.
    /// </summary>
    [Register("com.socratic.smsforwarder.ComposeSmsActivity")]
    [Activity(
        Label = "SMS Forwarder",
        Exported = true,
        Theme = "@android:style/Theme.Translucent.NoTitleBar",
        LaunchMode = LaunchMode.SingleTop)]
    [IntentFilter(
        new[] { Intent.ActionSendto },
        Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
        DataSchemes = new[] { "sms", "smsto", "mms", "mmsto" })]
    [IntentFilter(
        new[] { Intent.ActionView, Intent.ActionSend },
        Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
        DataSchemes = new[] { "sms", "smsto", "mms", "mmsto" })]
    public class ComposeSmsActivity : Activity
    {
        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            ComposeRequest.Accept(() => ExtractRecipient(Intent), () => ExtractBody(Intent),
                () => StartActivity(new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop)),
                Finish);
        }

        /// <summary>Primer numero de destino del intent (<c>smsto:+34600123456</c>).</summary>
        internal static string? ExtractRecipient(Intent? intent) =>
            ComposeRequest.Recipient(intent?.Data?.SchemeSpecificPart, global::Android.Net.Uri.Decode);

        /// <summary>Texto propuesto: <c>sms_body</c>, <c>EXTRA_TEXT</c> o el parametro <c>body</c> de la URI.</summary>
        internal static string? ExtractBody(Intent? intent) => intent == null ? null :
            ComposeRequest.Body(intent.GetStringExtra("sms_body"), intent.GetStringExtra(Intent.ExtraText),
                () => intent.Data?.GetQueryParameter("body"));
    }
}
