using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;
using SMSForwarder.Platforms.Android;
using AndroidView = Android.Views.View;

namespace SMSForwarder
{

    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
          ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density, ScreenOrientation = ScreenOrientation.Portrait)]
    public class MainActivity : MauiAppCompatActivity
    {
        private SmsReceiver smsReceiver;
        private IntentFilter intentFilter_SMS_RECEIVED;


        private void CheckAndRequestAutostart()
        {
            Context context = Platform.AppContext;
            //AutostartHelper.OpenAutostartSettings(context);
        }
        public async Task<bool> SolicitarPermisosAsync()
        {
            try
            {
                // Solicitar permiso para recibir SMS
                var statusReceiveSms = await Permissions.RequestAsync<SmsPermissions.ReceiveSms>();
                if (statusReceiveSms != PermissionStatus.Granted)
                {
                    Console.WriteLine("Permiso RECEIVE_SMS no otorgado.");
                    return false;
                }

                // Solicitar permiso para enviar SMS
                var statusSendSms = await Permissions.RequestAsync<SmsPermissions.SendSms>();
                if (statusSendSms != PermissionStatus.Granted)
                {
                    Console.WriteLine("Permiso SEND_SMS no otorgado.");
                    return false;
                }

                Console.WriteLine("Todos los permisos fueron otorgados.");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error al solicitar permisos: {ex.Message}");
                return false;
            }
        }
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

            // Politica de Play para apps que son gestor por defecto: el dialogo de "app de SMS
            // predeterminada" tiene que salir ANTES que cualquier permiso en tiempo de ejecucion.
            // Siendo la app por defecto, Android concede los permisos de SMS sin preguntar.
            try
            {
                var store = new MessageStore();
                if (store.CanBeDefault && !MessageStore.IsAppDefault(this))
                    await MessageStore.RequestDefaultAsync(this);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error al pedir el rol de app de SMS por defecto: {ex.Message}");
            }
            finally
            {
                SMSForwarder.Services.DefaultRolePrompt.MarkDone();
            }

            // Permiso de notificaciones (Android 13+) para avisar de SMS entrantes. No bloquea.
            try
            {
                if ((int)Build.VERSION.SdkInt >= 33)
                    await Permissions.RequestAsync<Permissions.PostNotifications>();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Permiso de notificaciones no concedido: {ex.Message}");
            }

            // Solicitar permisos y registrar el receptor solo si se obtienen
            bool permisosOtorgados = await SolicitarPermisosAsync();
            if (permisosOtorgados)
            {
                try
                {
                    RegisterReceiver(smsReceiver, intentFilter_SMS_RECEIVED);
                    Console.WriteLine("SmsReceiver registrado correctamente.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error al registrar SmsReceiver: {ex.Message}");
                }
            }
            else
            {
                Console.WriteLine("No se registró SmsReceiver por falta de permisos.");
            }

            CheckAndRequestAutostart();
        }


        protected override void OnResume()
        {
            base.OnResume();

            // Peticion externa de "enviar mensaje" (ver ComposeSmsActivity): ya hay UI, se abre
            // la pantalla de redaccion con el destinatario y el texto que traia el intent.
            TryHandlePendingCompose();
        }

        private static void TryHandlePendingCompose()
        {
            if (!PendingCompose.TryTake(out var to, out var body)) return;

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    // En arranque en frio Shell tarda un instante en existir.
                    for (var i = 0; i < 20 && Shell.Current is null; i++)
                        await Task.Delay(100);
                    if (Shell.Current is null) return;

                    var parameters = new ShellNavigationQueryParameters();
                    if (!string.IsNullOrWhiteSpace(to)) parameters["to"] = to;
                    if (!string.IsNullOrEmpty(body)) parameters["body"] = body;

                    // Con la redaccion ya abierta se rellena esa: apilar otra encima dejaba el
                    // Shell atascado (ni atras ni «Cancelar» salian).
                    if (Shell.Current.CurrentPage is Pages.ComposePage open)
                    {
                        open.ApplyQueryAttributes(parameters);
                        return;
                    }

                    await AppPlatform.GoToAsync(nameof(Pages.ComposePage), parameters);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error al abrir la redaccion de mensaje: {ex.Message}");
                }
            });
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

