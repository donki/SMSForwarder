using Android.Content;
using Android.OS;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Los ajustes del dispositivo que abre <see cref="SmsPermissions"/> (inicio automatico de cada
    /// fabricante y optimizacion de bateria). Que se abre en cada caso se decide alli, con pruebas.
    /// </summary>
    public sealed class DeviceSettings : IDeviceSettings
    {
        private static Context Current => Platform.CurrentActivity ?? global::Android.App.Application.Context;

        public string? Manufacturer => Build.Manufacturer;

        public bool SdkAtLeastM => Build.VERSION.SdkInt >= BuildVersionCodes.M;

        public bool? IsIgnoringBatteryOptimizations() =>
            (Current.GetSystemService(Context.PowerService) as PowerManager)?.IsIgnoringBatteryOptimizations(Current.PackageName);

        public void OpenComponent(string package, string activity) =>
            Start(new Intent().SetComponent(new ComponentName(package, activity)));

        public void OpenAppDetails() =>
            Start(new Intent(global::Android.Provider.Settings.ActionApplicationDetailsSettings, PackageUri()));

        // La lista de optimizacion de bateria, no la peticion directa (ACTION_REQUEST_IGNORE_...):
        // esa exige declarar REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, que Play restringe, y sin ella
        // Ajustes se cierra al momento y no se ve nada (visto en un Vivo con Android 16, 2026-12-06).
        // Si el fabricante no tiene la lista, la ficha de la aplicacion.
        public void OpenIgnoreBatteryOptimizations()
        {
            try
            {
                Start(new Intent(global::Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings));
            }
            catch (ActivityNotFoundException)
            {
                OpenAppDetails();
            }
        }

        public Task<PermissionStatus> CheckSmsAsync() => AppPlatform.CheckStatusAsync<Permissions.Sms>();

        public Task<PermissionStatus> RequestSmsAsync() => AppPlatform.RequestAsync<Permissions.Sms>();

        public bool ShouldShowSmsRationale() => Permissions.ShouldShowRationale<Permissions.Sms>();

        private static global::Android.Net.Uri? PackageUri() => global::Android.Net.Uri.Parse($"package:{Current.PackageName}");

        private static void Start(Intent? intent)
        {
            var context = Current;
            intent!.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
    }
}
