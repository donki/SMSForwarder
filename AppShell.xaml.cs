using SMSForwarder.Pages;
using SMSForwarder.Services;

namespace SMSForwarder
{
    public partial class AppShell : Shell
    {
        private readonly ILocalizationService _localizationService;

        public AppShell()
        {
            InitializeComponent();

            // Solo las pantallas apiladas. Mensajes, Diagnosticos y Acerca de ya tienen su ruta en el
            // ShellContent de AppShell.xaml: registrarlas tambien aqui hacia ambigua la ruta al volver
            // con ".." desde Redactar (Mensajes > Detalle > Redactar > Enviar) y el envio daba
            // «Ambiguous routes matched for ... MessagesPage/MessageDetailPage» (2026-11-12).
            Routing.RegisterRoute(nameof(ComposePage), typeof(ComposePage));
            Routing.RegisterRoute(nameof(MessageDetailPage), typeof(MessageDetailPage));
            Routing.RegisterRoute(nameof(DestinationPage), typeof(DestinationPage));

            // Obtener el servicio de localización desde el contenedor de servicios
            _localizationService = IPlatformApplication.Current?.Services.GetService<ILocalizationService>() ?? new LocalizationService();
            _localizationService.LanguageChanged += OnLanguageChanged;

            // Actualizar strings localizados
            UpdateLocalizedStrings();
        }

        /// <summary>
        /// Atras (Mobile 7): primero se cierra lo que haya encima (el menu lateral, el modo de
        /// seleccion multiple del buzon); con una pantalla apilada (mensaje, redaccion, filtros de
        /// un numero), la desapila el Shell; en Configuracion, Diagnosticos o Acerca de abiertas
        /// desde el menu vuelve al buzon, que es el inicio; y en el buzon la app se oculta.
        /// Va aqui y no en la pagina porque el Shell se queda el gesto de atras de su pagina raiz.
        /// Hasta la 2026.09.27.0 lo decidia MainActivity.OnBackPressed y ocultaba la app siempre.
        /// </summary>
        protected override bool OnBackButtonPressed()
        {
            // Un dialogo abierto (p. ej. «Reenviar a...») se cierra antes que nada: es una capa
            // dentro de la pagina y, sin esto, atras salia de la pantalla dejandolo a medias.
            if (SocShared.ModernDialogBack.TryDismiss(CurrentPage))
                return true;
            if (FlyoutIsPresented)
            {
                FlyoutIsPresented = false;
                return true;
            }
            if (CurrentPage is MessagesPage { IsSelecting: true } messages)
            {
                messages.CancelSelection();
                return true;
            }
            if (Navigation.NavigationStack.Count > 1)
                return base.OnBackButtonPressed();
            if (CurrentItem != MessagesItem)
            {
                CurrentItem = MessagesItem;
                return true;
            }
            return AppPlatform.MoveTaskToBack() || base.OnBackButtonPressed();
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            AppPlatform.BeginInvokeOnMainThread(UpdateLocalizedStrings);
        }

        private void UpdateLocalizedStrings()
        {
            // Actualizar header
            HeaderTitle.Text = "SMS Forwarder";

            // Actualizar items del menú
            MessagesItem.Title = _localizationService.GetString("menu.messages");
            SettingsItem.Title = _localizationService.GetString("menu.settings");
            DiagnosticsItem.Title = _localizationService.GetString("menu.diagnostics");
            AboutItem.Title = _localizationService.GetString("menu.about");

            // Actualizar footer
            // La version se lee del paquete: escrita a mano se quedaba vieja (decia 2026.08.02.0).
            FooterVersion.Text = $"v{AppPlatform.AppInfo.VersionString}";
        }
    }
}
