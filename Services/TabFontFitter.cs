namespace SMSForwarder.Services
{
    /// <summary>
    /// Elige el tamano de letra de unas pestanas de una sola linea para que la palabra quepa
    /// entera en el ancho que tienen. Con la letra del sistema muy grande, una pestana de media
    /// fila no da para «Enviados»: en vez de partirla o recortarla se baja la letra, de medio
    /// punto en medio punto, hasta que quepa o se llegue al minimo (2026-11-16).
    /// </summary>
    public static class TabFontFitter
    {
        /// <summary>Por debajo de esto ya no se lee bien; se queda aqui aunque no quepa.</summary>
        public const double MinFontSize = 9;

        /// <summary>Paso con el que se baja la letra.</summary>
        public const double Step = 0.5;

        /// <param name="maxFontSize">Tamano de diseno (el que se usa si cabe).</param>
        /// <param name="available">Ancho que tiene cada pestana.</param>
        /// <param name="measure">
        /// Ancho natural (en una linea) de la pestana mas ancha con ese tamano de letra. Si no se
        /// puede medir (sin handler, en las pruebas) devuelve 0 y se queda el tamano de diseno.
        /// </param>
        public static double Fit(double maxFontSize, double available, Func<double, double> measure)
        {
            ArgumentNullException.ThrowIfNull(measure);
            if (double.IsNaN(available) || double.IsInfinity(available) || available <= 0)
                return maxFontSize;

            var size = maxFontSize;
            while (size > MinFontSize && measure(size) > available)
                size = Math.Max(MinFontSize, size - Step);
            return size;
        }
    }
}
