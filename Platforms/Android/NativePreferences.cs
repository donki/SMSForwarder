using Android.Content;
using SMSForwarder.Models;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Las preferencias nativas de la app (<c>{paquete}_preferences</c>), de donde lee los destinos
    /// el receptor de SMS (<see cref="ForwardingCore"/>), que puede arrancar sin MAUI.
    /// </summary>
    public static class NativePreferences
    {
        public static void WriteDestinations(string destinationsJson, string phonesJson)
        {
            var context = global::Android.App.Application.Context;
            var editor = context.GetSharedPreferences($"{context.PackageName}_preferences", FileCreationMode.Private)?.Edit();
            editor?.PutString(ForwardDestinations.DestinationsKey, destinationsJson);
            editor?.PutString(ForwardDestinations.PhonesKey, phonesJson);
            editor?.Apply();
        }
    }
}
