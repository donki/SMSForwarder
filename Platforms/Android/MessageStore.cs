using Android.App;
using Android.App.Roles;
using Android.Content;
using Android.OS;
using AndroidTelephony = Android.Provider.Telephony;
using AndroidSmsManager = Android.Telephony.SmsManager;
using SMSForwarder.Models;
using SMSForwarder.Services;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Implementacion Android de <see cref="IMessageStore"/>: acceso al proveedor de SMS del
    /// sistema (content://sms) y peticion del rol de app de SMS por defecto. Lo que decide (como se
    /// lee una fila, cuando se trocea un SMS, que dice el rol) vive en <see cref="SmsProvider"/>,
    /// <see cref="SmsSending"/> y <see cref="DefaultSmsRole"/>, con sus pruebas; aqui solo quedan
    /// las llamadas a Android.
    /// </summary>
    public class MessageStore : IMessageStore
    {
        public const int RequestDefaultCode = DefaultSmsRole.RequestCode;

        public bool IsSupported => true;

        public bool IsDefaultSmsApp => IsAppDefault(global::Android.App.Application.Context);

        public bool CanBeDefault =>
            DefaultSmsRole.CanBeDefault(new RoleHost(Platform.CurrentActivity ?? global::Android.App.Application.Context));

        /// <summary>True si esta app es el gestor de SMS por defecto (ver <see cref="DefaultSmsRole.IsDefault"/>).</summary>
        public static bool IsAppDefault(Context context) => DefaultSmsRole.IsDefault(new RoleHost(context));

        public Task<bool> RequestDefaultAsync() => RequestDefaultAsync(Platform.CurrentActivity);

        /// <summary>
        /// Igual que <see cref="RequestDefaultAsync()"/> pero con la actividad explicita: MainActivity
        /// lo llama desde OnCreate, cuando Platform.CurrentActivity puede no estar puesta aun.
        /// </summary>
        public static Task<bool> RequestDefaultAsync(Activity? activity) =>
            DefaultSmsRole.RequestAsync(activity == null ? null : new RoleHost(activity));

        /// <summary>Enlazado desde MainActivity.OnActivityResult. Devuelve true si el resultado era nuestro.</summary>
        public static bool HandleActivityResult(int requestCode, Context context) =>
            DefaultSmsRole.HandleResult(requestCode, new RoleHost(context));

        /// <summary>RoleManager y el ajuste antiguo, preguntados en el momento (cada propiedad, una llamada).</summary>
        private sealed class RoleHost(Context context) : ISmsRoleHost
        {
            private RoleManager? Roles => (RoleManager?)context.GetSystemService(Context.RoleService);
            public bool SdkAtLeastQ => Build.VERSION.SdkInt >= BuildVersionCodes.Q;
            public bool HasTelephony => context.PackageManager?.HasSystemFeature(global::Android.Content.PM.PackageManager.FeatureTelephony) == true;
            public bool HasRoleManager => Roles != null;
            public bool IsRoleAvailable => Roles?.IsRoleAvailable(RoleManager.RoleSms) == true;
            public bool IsRoleHeld => Roles?.IsRoleHeld(RoleManager.RoleSms) == true;
            public string? LegacyDefaultPackage => AndroidTelephony.Sms.GetDefaultSmsPackage(context);
            public string? PackageName => context.PackageName;
            public void StartRoleRequest(int requestCode) => ((Activity)context).StartActivityForResult(Roles!.CreateRequestRoleIntent(RoleManager.RoleSms), requestCode);
            public void StartLegacyRequest(int requestCode)
            {
                var change = new Intent(AndroidTelephony.Sms.Intents.ActionChangeDefault);
                change.PutExtra(AndroidTelephony.Sms.Intents.ExtraPackageName, context.PackageName);
                ((Activity)context).StartActivityForResult(change, requestCode);
            }
        }

        public Task<List<SmsMessageItem>> GetInboxAsync() => Task.Run(() => SmsProvider.Query(Resolver.Open(), isInbox: true));

        public Task<List<SmsMessageItem>> GetSentAsync() => Task.Run(() => SmsProvider.Query(Resolver.Open(), isInbox: false));

        public Task<bool> DeleteAsync(SmsMessageItem message) => Task.Run(() => SmsProvider.Delete(Resolver.Open(), message));

        public Task<bool> MarkReadAsync(SmsMessageItem message) => Task.Run(() => SmsProvider.MarkRead(Resolver.Open(), message));

        /// <summary>El ContentResolver de la app sobre content://sms.</summary>
        private sealed class Resolver(ContentResolver resolver) : ISmsResolver
        {
            public static ISmsResolver? Open() => global::Android.App.Application.Context.ContentResolver is { } r ? new Resolver(r) : null;
            public IDisposableSmsCursor? Query(bool isInbox) =>
                (isInbox ? AndroidTelephony.Sms.Inbox.ContentUri : AndroidTelephony.Sms.Sent.ContentUri) is { } uri &&
                resolver.Query(uri, SmsProvider.Projection, null, null, SmsProvider.SortOrder) is { } c ? new AndroidCursor(c) : null;
            public int Delete(long id) => resolver.Delete(MessageUri(id), null, null);
            public int MarkRead(long id)
            {
                var values = new ContentValues();
                values.Put(SmsProvider.ColRead, 1);
                return resolver.Update(MessageUri(id), values, null, null);
            }
            private static global::Android.Net.Uri MessageUri(long id) => ContentUris.WithAppendedId(AndroidTelephony.Sms.ContentUri!, id);
        }


        public Task<bool> SendAsync(string address, string body) =>
            Task.Run(() => SmsSending.Send(Transport.Open, address, body));

        /// <summary>SmsManager para mandar y el proveedor para guardar en Enviados.</summary>
        private sealed class Transport(AndroidSmsManager sms) : ISmsTransport, IDisposable
        {
#pragma warning disable CS0618
            public static ISmsTransport? Open() => AndroidSmsManager.Default is { } sms ? new Transport(sms) : null;
#pragma warning restore CS0618
            public void SendText(string address, string body) => sms.SendTextMessage(address, null, body, null, null);
            public void SendMultipart(string address, string body) => sms.SendMultipartTextMessage(address, null, sms.DivideMessage(body), null, null);
            public void SaveSent(string address, string body) =>
                Insert(global::Android.App.Application.Context, AndroidTelephony.Sms.Sent.ContentUri!,
                    SmsProvider.SentRow(address, body, Java.Lang.JavaSystem.CurrentTimeMillis()));
            public void Dispose() => sms.Dispose();
        }

        /// <summary>
        /// Guarda un SMS entrante en el buzon del sistema. La llama <see cref="SmsDeliverReceiver"/>
        /// cuando la app es la predeterminada (responsable de la persistencia). Si falla, lanza: lo
        /// recoge y registra <see cref="IncomingSms.Handle"/>, y el aviso y el reenvio siguen.
        /// </summary>
        public static void PersistInbox(Context context, string sender, string body, long timestampMillis) =>
            Insert(context, AndroidTelephony.Sms.Inbox.ContentUri!,
                SmsProvider.InboxRow(sender, body, timestampMillis, Java.Lang.JavaSystem.CurrentTimeMillis()));

        private static void Insert(Context context, global::Android.Net.Uri uri, SmsRow row)
        {
            var resolver = context.ContentResolver;
            if (resolver == null) return;
            var values = new ContentValues();
            values.Put(SmsProvider.ColAddress, row.Address);
            values.Put(SmsProvider.ColBody, row.Body);
            values.Put(SmsProvider.ColDate, row.DateMillis);
            values.Put(SmsProvider.ColRead, row.Read);
            values.Put(SmsProvider.ColType, row.Type);
            resolver.Insert(uri, values);
        }
    }
}
