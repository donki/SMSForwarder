namespace SMSForwarder.Services
{
    /// <summary>
    /// Una peticion a otra actividad que contesta mas tarde (OnActivityResult): el selector de
    /// contactos, el dialogo de app de SMS predeterminada. Solo hay una abierta a la vez; si se
    /// abre otra, la anterior se cierra con <c>abandoned</c> para que nadie se quede esperando.
    /// </summary>
    public sealed class PendingRequest<T>
    {
        private TaskCompletionSource<T>? _pending;

        public bool IsOpen => _pending is not null;

        public Task<T> Begin(T abandoned)
        {
            _pending?.TrySetResult(abandoned);
            var tcs = new TaskCompletionSource<T>();
            _pending = tcs;
            return tcs.Task;
        }

        /// <summary>Olvida la peticion abierta sin contestarla (no se pudo lanzar).</summary>
        public void Clear() => _pending = null;

        /// <summary>Contesta la peticion abierta, si la hay, y la cierra.</summary>
        public void Complete(T result)
        {
            var tcs = _pending;
            _pending = null;
            tcs?.TrySetResult(result);
        }
    }

    /// <summary>
    /// El selector de contactos sin Android: abrirlo (una vez) y entender su respuesta. La
    /// plataforma lanza el ACTION_PICK y lee el numero de la fila devuelta.
    /// </summary>
    public sealed class ContactPickerFlow(int requestCode)
    {
        private readonly PendingRequest<string?> _pending = new();

        public int RequestCode { get; } = requestCode;

        public bool IsOpen => _pending.IsOpen;

        /// <summary>Lanza el selector con <paramref name="start"/>; null en el acto si no hay actividad.</summary>
        public Task<string?> PickAsync(bool hasActivity, Action start)
        {
            if (!hasActivity)
                return Task.FromResult<string?>(null);

            var task = _pending.Begin(null);
            try
            {
                start();
            }
            catch (Exception)
            {
                _pending.Clear();
                throw;
            }
            return task;
        }

        /// <summary>
        /// El numero de la fila que devuelve el selector (la columna DATA1 de Phone): null si no hay
        /// cursor, fila o columna. Cierra el cursor.
        /// </summary>
        public static string? ReadColumn(IDisposableSmsCursor? cursor, string column)
        {
            using (cursor)
            {
                if (cursor?.MoveToNext() != true)
                    return null;
                var index = cursor.GetColumnIndex(column);
                return index < 0 ? null : cursor.GetString(index);
            }
        }

        /// <summary>
        /// Respuesta de una actividad. True si era la del selector; el numero lo lee
        /// <paramref name="readNumber"/> (si falla, se contesta null).
        /// </summary>
        public bool HandleResult(int requestCode, bool ok, bool hasData, Func<string?> readNumber)
        {
            if (requestCode != RequestCode)
                return false;
            if (!_pending.IsOpen)
                return true;

            string? number = null;
            if (ok && hasData)
            {
                try { number = readNumber(); }
                catch (Exception) { number = null; }
            }
            _pending.Complete(number);
            return true;
        }
    }
}
