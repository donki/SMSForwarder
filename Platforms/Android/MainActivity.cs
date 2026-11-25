using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;
using SMSForwarder.Platforms.Android;
using SMSForwarder.Services;
using AndroidView = Android.Views.View;

namespace SMSForwarder
{

    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
          ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density, ScreenOrientation = ScreenOrientation.Portrait)]
    public class MainActivity : MauiAppCompatActivity
    {
        private SmsReceiver smsReceiver;
        private IntentFilter intentFilter_SMS_RECEIVED;

        protected override async void OnCreate(Bundle savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            AppPlatform.MoveTaskToBack = () => MoveTaskToBack(true);
            AppPlatform.StartEmailChooser = StartEmailChooser;

            ApplySystemBarInsets();

            // Inicializar componentes básicos primero
            intentFilter_SMS_RECEIVED = new IntentFilter("android.provider.Telephony.SMS_RECEIVED")
            {
                Priority = (int)IntentFilterPriority.HighPriority
            };
            smsReceiver = new SmsReceiver();

            // Rol de SMS, notificaciones, permisos de SMS y receptor, en ese orden (StartupFlow).
            await StartupFlow.RunAsync(new StartupHost(this));
        }

        /// <summary>Lo que pide el arranque, contestado por Android.</summary>
        private sealed class StartupHost(MainActivity activity) : IStartupHost
        {
            public bool CanBeDefault => new MessageStore().CanBeDefault;
            public bool IsDefault => MessageStore.IsAppDefault(activity);
            public Task RequestDefaultAsync() => MessageStore.RequestDefaultAsync(activity);
            public int SdkInt => (int)Build.VERSION.SdkInt;
            public Task RequestNotificationsAsync() => Permissions.RequestAsync<Permissions.PostNotifications>();
            public Task<PermissionStatus> RequestReceiveSmsAsync() => Permissions.RequestAsync<SmsPermissions.ReceiveSms>();
            public Task<PermissionStatus> RequestSendSmsAsync() => Permissions.RequestAsync<SmsPermissions.SendSms>();
            public void RegisterSmsReceiver() => activity.RegisterReceiver(activity.smsReceiver, activity.intentFilter_SMS_RECEIVED);
        }

        protected override void OnResume()
        {
            base.OnResume();

            // Peticion externa de "enviar mensaje" (ver ComposeSmsActivity): ya hay UI, se abre
            // la pantalla de redaccion con el destinatario y el texto que traia el intent.
            ComposeRequest.OpenPending();
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
        {
            base.OnActivityResult(requestCode, resultCode, data);

            // Resultado del selector de contactos del sistema (ver ContactPicker).
            ContactPicker.HandleActivityResult(requestCode, resultCode, data);

            // Resultado de la peticion de "app de SMS por defecto" (ver MessageStore).
            MessageStore.HandleActivityResult(requestCode, this);
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();

            // Desregistrar el receptor de SMS
            if (smsReceiver != null)
            {
                UnregisterReceiver(smsReceiver);
                Console.WriteLine("SmsReceiver desregistrado correctamente.");
            }
        }

        // Sin OnBackPressed a proposito (Mobile 7): si la actividad se queda el boton de atras, el
        // Shell y las paginas no lo ven y la app se ocultaba desde cualquier pantalla. Lo decide
        // AppShell.OnBackButtonPressed, que sabe si hay pantalla anterior.

        // Android 15 dibuja de borde a borde: separa el contenido del reloj y de la barra inferior.
        private void ApplySystemBarInsets()
        {
            var content = FindViewById(global::Android.Resource.Id.Content);
            if (content is null) return;
            content.SetBackgroundColor(global::Android.Graphics.Color.ParseColor("#2A1CB8")); // indigo de marca
            ViewCompat.SetOnApplyWindowInsetsListener(content, new SystemBarInsetsListener());
            var controller = Window is not null ? WindowCompat.GetInsetsController(Window, Window.DecorView) : null;
            if (controller is not null)
            {
                controller.AppearanceLightStatusBars = false;
                controller.AppearanceLightNavigationBars = false;
            }
        }

        private class SystemBarInsetsListener : Java.Lang.Object, IOnApplyWindowInsetsListener
        {
            public WindowInsetsCompat OnApplyWindowInsets(AndroidView? view, WindowInsetsCompat? insets)
            {
                var consumed = WindowInsetsCompat.Consumed!;
                if (view is null || insets is null) return consumed;
                var bars = insets.GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout());
                if (bars is not null) view.SetPadding(bars.Left, bars.Top, bars.Right, bars.Bottom);
                return consumed;
            }
        }

        /// <summary>
        /// Selector del sistema con todas las apps de correo instaladas, que es mas fiable que dejar
        /// que la plataforma elija una.
        /// </summary>
        private bool StartEmailChooser(string subject, string body, string chooserTitle)
        {
            var emailIntent = new Intent(Intent.ActionSendto);
            emailIntent.SetData(Android.Net.Uri.Parse("mailto:jsoladelarosa@gmail.com"));
            emailIntent.PutExtra(Intent.ExtraSubject, subject);
            emailIntent.PutExtra(Intent.ExtraText, body);

            var chooser = Intent.CreateChooser(emailIntent, chooserTitle);
            if (chooser is null)
                return false;

            StartActivity(chooser);
            return true;
        }
    }
}
