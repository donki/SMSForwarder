using Android.App;
using Android.Content;
using Android.Provider;
using SMSForwarder.Services;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Selector de contactos basado en ACTION_PICK sobre la tabla de telefonos.
    ///
    /// La app de contactos del sistema delega permiso de lectura sobre el URI que devuelve,
    /// asi que leer ese URI no requiere READ_CONTACTS.
    ///
    /// Detalle importante: se hace ACTION_PICK sobre Phone.ContentUri (no sobre
    /// Contacts.ContentUri) para que el URI devuelto sea ya la fila del telefono y el numero
    /// se lea de ahi directamente. Consultar despues Phone.ContentUri por contact id -que es
    /// lo que hace Contacts.Default.PickContactAsync de MAUI- queda fuera de esa delegacion
    /// y volveria a exigir el permiso, que es justo lo que esta clase evita.
    ///
    /// El ciclo de la peticion (una abierta a la vez, respuesta cancelada o fallida = null) vive en
    /// <see cref="ContactPickerFlow"/>, con sus pruebas.
    /// </summary>
    public class ContactPicker : IContactPicker
    {
        private static readonly ContactPickerFlow Flow = new(9001);

        public Task<string?> PickPhoneNumberAsync()
        {
            var activity = Platform.CurrentActivity;
            return Flow.PickAsync(activity is not null, () =>
                activity!.StartActivityForResult(
                    new Intent(Intent.ActionPick, ContactsContract.CommonDataKinds.Phone.ContentUri), Flow.RequestCode));
        }

        /// <summary>
        /// Enlazado desde MainActivity.OnActivityResult.
        /// Devuelve true si el resultado pertenecia al selector de contactos.
        /// </summary>
        public static bool HandleActivityResult(int requestCode, Result resultCode, Intent? data) =>
            Flow.HandleResult(requestCode, resultCode == Result.Ok, data?.Data is not null, () => ReadNumber(data!.Data!));

        private static string? ReadNumber(global::Android.Net.Uri uri)
        {
            // En una fila de Phone, la columna Data (DATA1) es el numero de telefono. Solo se lee el
            // URI devuelto: la delegacion del selector cubre esta lectura.
            var numberColumn = ContactsContract.CommonDataKinds.Phone.InterfaceConsts.Data!;
            var cursor = global::Android.App.Application.Context.ContentResolver?.Query(uri, new[] { numberColumn }, null, null, null);
            return ContactPickerFlow.ReadColumn(cursor is null ? null : new AndroidCursor(cursor), numberColumn);
        }
    }
}
