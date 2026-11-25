using Android.Database;
using SMSForwarder.Services;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>Un cursor de Android visto como <see cref="IDisposableSmsCursor"/> (lo que leen las clases comunes).</summary>
    internal sealed class AndroidCursor(ICursor c) : IDisposableSmsCursor
    {
        public int GetColumnIndex(string column) => c.GetColumnIndex(column);
        public bool MoveToNext() => c.MoveToNext();
        public long GetLong(int index) => c.GetLong(index);
        public string? GetString(int index) => c.GetString(index);
        public int GetInt(int index) => c.GetInt(index);
        public void Dispose() => c.Dispose();
    }
}
