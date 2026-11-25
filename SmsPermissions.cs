using SMSForwarder;

/// <summary>
/// Lo que la app abre en los ajustes del dispositivo para que el reenvio siga vivo en segundo plano:
/// el inicio automatico de cada fabricante y la optimizacion de bateria. En Android lo pone
/// <c>Platforms/Android/DeviceSettings</c>; en las pruebas, un doble.
/// </summary>
public interface IDeviceSettings
{
    string? Manufacturer { get; }

    /// <summary>Android 6.0 o mas (donde existe la optimizacion de bateria).</summary>
    bool SdkAtLeastM { get; }

    /// <summary>Si la app esta fuera de la optimizacion de bateria; null si no hay PowerManager.</summary>
    bool? IsIgnoringBatteryOptimizations();

    /// <summary>Abre una pantalla concreta de otra app (la del fabricante).</summary>
    void OpenComponent(string package, string activity);

    /// <summary>Abre la ficha de la app en los ajustes.</summary>
    void OpenAppDetails();

    /// <summary>Abre la peticion de quitar la app de la optimizacion de bateria.</summary>
    void OpenIgnoreBatteryOptimizations();

    /// <summary>El permiso de SMS de MAUI (Permissions.Sms): comprobar, pedir y si hay que explicarlo.</summary>
    Task<PermissionStatus> CheckSmsAsync();
    Task<PermissionStatus> RequestSmsAsync();
    bool ShouldShowSmsRationale();
}

public class SmsPermissions
{
    /// <summary>Los ajustes del dispositivo; null fuera de Android (todo concedido).</summary>
    public static IDeviceSettings? Device { get; set; }
#if ANDROID
        = new SMSForwarder.Platforms.Android.DeviceSettings();
#endif

    /// <summary>Espera tras abrir un ajuste antes de volver a mirarlo; las pruebas la acortan.</summary>
    public static Func<TimeSpan, Task> Delay { get; set; } = Task.Delay;

    /// <summary>
    /// Pantalla de inicio automatico de cada fabricante (paquete y actividad); null si no hay una
    /// conocida y hay que abrir la ficha de la app.
    /// </summary>
    public static (string Package, string Activity)? AutostartScreen(string? manufacturer)
    {
        bool Is(string name) => manufacturer?.Contains(name, StringComparison.OrdinalIgnoreCase) == true;

        if (Is("xiaomi")) return ("com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity");
        if (Is("huawei")) return ("com.huawei.systemmanager", "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity");
        if (Is("oppo")) return ("com.coloros.safecenter", "com.coloros.safecenter.permission.startup.StartupAppListActivity");
        if (Is("vivo")) return ("com.vivo.permissionmanager", "com.vivo.permissionmanager.activity.BgStartUpManagerActivity");
        if (Is("samsung")) return ("com.samsung.android.lool", "com.samsung.android.sm.ui.battery.BatteryActivity");
        if (Is("oneplus")) return ("com.oneplus.security", "com.oneplus.security.chainlaunch.view.ChainLaunchAppListActivity");
        return null;
    }

    // Clase para manejar permisos de autostart
    public class AutoStartPermission : Permissions.BasePermission
    {
        // Cada fabricante tiene su propio sistema y ninguno se puede consultar: siempre Unknown.
        public override Task<PermissionStatus> CheckStatusAsync() =>
            Task.FromResult(Device is null ? PermissionStatus.Granted : PermissionStatus.Unknown);

        public override Task<PermissionStatus> RequestAsync()
        {
            var device = Device;
            if (device is null) return Task.FromResult(PermissionStatus.Granted);
            try
            {
                // Intentar abrir configuración de autostart según el fabricante
                if (AutostartScreen(device.Manufacturer) is { } screen)
                    device.OpenComponent(screen.Package, screen.Activity);
                else
                    device.OpenAppDetails();

                return Task.FromResult(PermissionStatus.Unknown); // No podemos verificar automáticamente
            }
            catch
            {
                return Task.FromResult(PermissionStatus.Denied);
            }
        }

        public override bool ShouldShowRationale() => true;

        public override void EnsureDeclared()
        {
            // No requiere declaración en manifest
        }
    }

    // Clase para manejar optimización de batería
    public class BatteryOptimizationPermission : Permissions.BasePermission
    {
        public override Task<PermissionStatus> CheckStatusAsync()
        {
            var device = Device;
            if (device is null) return Task.FromResult(PermissionStatus.Granted);
            try
            {
                if (!device.SdkAtLeastM) return Task.FromResult(PermissionStatus.Granted);
                return Task.FromResult(device.IsIgnoringBatteryOptimizations() switch
                {
                    true => PermissionStatus.Granted,
                    false => PermissionStatus.Denied,
                    null => PermissionStatus.Granted,
                });
            }
            catch
            {
                return Task.FromResult(PermissionStatus.Unknown);
            }
        }

        public override async Task<PermissionStatus> RequestAsync()
        {
            var device = Device;
            if (device is null) return PermissionStatus.Granted;
            try
            {
                if (!device.SdkAtLeastM) return PermissionStatus.Granted;

                device.OpenIgnoreBatteryOptimizations();

                // Esperar un momento para que el usuario pueda interactuar
                await Delay(TimeSpan.FromSeconds(1));

                // Verificar el estado después de la solicitud
                return await CheckStatusAsync();
            }
            catch
            {
                return PermissionStatus.Denied;
            }
        }

        public override bool ShouldShowRationale() => true;

        public override void EnsureDeclared()
        {
            // Requiere permiso en manifest
        }
    }

    /// <summary>Recibir y enviar SMS son el mismo permiso de MAUI (Permissions.Sms).</summary>
    public abstract class SmsPermission : Permissions.BasePermission
    {
        public override Task<PermissionStatus> CheckStatusAsync() =>
            Device?.CheckSmsAsync() ?? Task.FromResult(PermissionStatus.Granted);

        public override Task<PermissionStatus> RequestAsync() =>
            Device?.RequestSmsAsync() ?? Task.FromResult(PermissionStatus.Granted);

        public override bool ShouldShowRationale() => Device?.ShouldShowSmsRationale() ?? false;

        public override void EnsureDeclared()
        {
            // No es necesario en MAUI moderno
        }
    }

    public class ReceiveSms : SmsPermission
    {
    }

    public class SendSms : SmsPermission
    {
    }
}
