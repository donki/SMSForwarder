using System.Collections.ObjectModel;
using SMSForwarder.Models;
using SMSForwarder.Services;

namespace SMSForwarder.Pages
{
    /// <summary>
    /// Buzon de mensajes: lista los SMS recibidos y enviados del proveedor del sistema, permite
    /// marcarlos como leidos, borrarlos (de uno en uno o varios a la vez) y responder. Es la
    /// pantalla que justifica READ_SMS y el rol de app de SMS por defecto: sin ella la app no
    /// gestionaria mensajes, solo los reenviaria.
    /// </summary>
    public partial class MessagesPage : ContentPage
    {
        private readonly IMessageStore _store;
        private readonly ILocalizationService _localization;
        private readonly ObservableCollection<SmsMessageItem> _messages = new();
        private bool _showingInbox = true;
        private bool _loading;
        private bool _reloadPending;
        private bool _isSelecting;

        public MessagesPage(IMessageStore store, ILocalizationService localization)
        {
            InitializeComponent();
            _store = store;
            _localization = localization;

            MessagesList.ItemsSource = _messages;

            UpdateLocalizedStrings();
            UpdateTabButtons();
            _localization.LanguageChanged += OnLanguageChanged;
        }

        /// <summary>
        /// Modo de seleccion multiple. Las filas lo miran por <c>x:Reference</c> para enseñar la
        /// casilla (y esconder el boton de borrar de la fila, que ahi sobra).
        /// </summary>
        public bool IsSelecting
        {
            get => _isSelecting;
            private set
            {
                if (_isSelecting == value) return;
                _isSelecting = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsNotSelecting));
            }
        }

        /// <summary>Lo contrario de <see cref="IsSelecting"/>: XAML no sabe negar un enlace.</summary>
        public bool IsNotSelecting => !_isSelecting;

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            // El buzon se abre a la vez que el arranque (StartupFlow): si su permiso no se concedio
            // porque salian los dialogos del arranque, recarga cuando el arranque los consigue.
            StartupFlow.SmsPermissionsGranted -= OnSmsPermissionsGranted;
            StartupFlow.SmsPermissionsGranted += OnSmsPermissionsGranted;
            UpdateDefaultAppBanner();
            await LoadAsync();
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            StartupFlow.SmsPermissionsGranted -= OnSmsPermissionsGranted;
        }

        private void OnSmsPermissionsGranted() =>
            AppPlatform.BeginInvokeOnMainThread(async () => await LoadAsync());

        /// <summary>
        /// Sale del modo de seleccion multiple. Lo llama el <c>AppShell</c> cuando se pulsa atras:
        /// el boton de atras de la pagina raiz se lo queda el Shell.
        /// </summary>
        public void CancelSelection() => LeaveSelectionMode();

        // ---------------------------------------------------------------- carga

        private async Task LoadAsync()
        {
            // Si ya esta cargando (esperando su permiso, por ejemplo), se repite al acabar: la carga
            // en curso puede haber visto el permiso sin conceder.
            if (_loading)
            {
                _reloadPending = true;
                return;
            }
            _loading = true;
            try
            {
                do
                {
                    _reloadPending = false;
                    await LoadOnceAsync();
                }
                while (_reloadPending);
            }
            finally
            {
                _loading = false;
            }
        }

        private async Task LoadOnceAsync()
        {
            try
            {
                if (!await EnsureSmsPermissionAsync())
                {
                    _messages.Clear();
                    return;
                }

                var items = _showingInbox
                    ? await _store.GetInboxAsync()
                    : await _store.GetSentAsync();

                _messages.Clear();
                foreach (var item in items)
                    _messages.Add(item);

                UpdateSelectionBar();
            }
            catch (Exception ex)
            {
                await AppPlatform.AlertAsync(this,
                    _localization.GetString("common.error"),
                    $"{_localization.GetString("messages.load_error")}: {ex.Message}",
                    _localization.GetString("common.ok"));
            }
        }

        /// <summary>Pide el permiso de SMS en el momento en que se abre el buzon, no al arrancar.</summary>
        private async Task<bool> EnsureSmsPermissionAsync()
        {
            try
            {
                await DefaultRolePrompt.Done;
                var status = await AppPlatform.CheckStatusAsync<Permissions.Sms>();
                if (status != PermissionStatus.Granted)
                    status = await AppPlatform.RequestAsync<Permissions.Sms>();
                return status == PermissionStatus.Granted;
            }
            catch
            {
                return false;
            }
        }

        // ------------------------------------------------------------- acciones

        private void OnInboxClicked(object? sender, EventArgs e) => SwitchTo(inbox: true);

        private void OnSentClicked(object? sender, EventArgs e) => SwitchTo(inbox: false);

        private async void SwitchTo(bool inbox)
        {
            if (_showingInbox == inbox) return;
            _showingInbox = inbox;
            LeaveSelectionMode();
            UpdateTabButtons();
            UpdateLocalizedStrings();
            await LoadAsync();
        }

        private async void OnRefreshClicked(object? sender, EventArgs e)
        {
            LeaveSelectionMode();
            await LoadAsync();
        }

        private async void OnComposeClicked(object? sender, EventArgs e)
            => await GoToComposeAsync(null);

        /// <summary>
        /// Al tocar un mensaje: si estamos seleccionando, marca o desmarca la fila; si no, se marca
        /// como leido y se abre el detalle.
        /// </summary>
        private async void OnMessageSelected(object? sender, SelectionChangedEventArgs e)
        {
            if (e.CurrentSelection.FirstOrDefault() is not SmsMessageItem message) return;

            // Se limpia la seleccion para poder volver a abrir el mismo mensaje al regresar.
            MessagesList.SelectedItem = null;

            if (IsSelecting)
            {
                message.IsSelected = !message.IsSelected;
                UpdateSelectionBar();
                return;
            }

            if (message.IsInbox && !message.IsRead)
            {
                try
                {
                    if (await _store.MarkReadAsync(message))
                        message.IsRead = true;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Messages] MarkRead: {ex.Message}");
                }
            }

            // Antes se saltaba directo a responder: no habia forma de leer un SMS largo, ni de
            // copiar el numero, ni de abrir un enlace (nota de autor del 2026-08-24).
            var parameters = new ShellNavigationQueryParameters { ["message"] = message };
            await AppPlatform.GoToAsync(nameof(MessageDetailPage), parameters);
        }

        // --------------------------------------------------- seleccion multiple

        private void OnSelectModeClicked(object? sender, EventArgs e)
        {
            if (IsSelecting)
                LeaveSelectionMode();
            else
                EnterSelectionMode();
        }

        private void OnCancelSelectionClicked(object? sender, EventArgs e) => LeaveSelectionMode();

        /// <summary>Marca todo o, si ya estaba todo marcado, lo desmarca.</summary>
        private void OnSelectAllClicked(object? sender, EventArgs e)
        {
            var marcar = _messages.Any(m => !m.IsSelected);
            foreach (var message in _messages)
                message.IsSelected = marcar;
            UpdateSelectionBar();
        }

        private void OnItemCheckedChanged(object? sender, CheckedChangedEventArgs e) => UpdateSelectionBar();

        private void EnterSelectionMode()
        {
            IsSelecting = true;
            SelectionBar.IsVisible = true;
            ComposeButton.IsVisible = false;
            UpdateSelectionBar();
        }

        private void LeaveSelectionMode()
        {
            foreach (var message in _messages)
                message.IsSelected = false;
            IsSelecting = false;
            SelectionBar.IsVisible = false;
            ComposeButton.IsVisible = true;
        }

        private void UpdateSelectionBar()
        {
            if (!IsSelecting) return;
            var count = _messages.Count(m => m.IsSelected);
            DeleteSelectedButton.IsEnabled = count > 0;
            DeleteSelectedButton.Text = count > 0
                ? string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    _localization.GetString("messages.delete_selected_count"), count)
                : _localization.GetString("messages.delete_selected");
        }

        // ------------------------------------------------------------- borrados

        private async void OnDeleteMessageClicked(object? sender, EventArgs e)
        {
            if (sender is not ImageButton { CommandParameter: SmsMessageItem message }) return;
            if (!await EnsureCanDeleteAsync()) return;

            var confirmed = await AppPlatform.AlertAsync(this,
                _localization.GetString("common.delete"),
                _localization.GetString("messages.confirm_delete"),
                _localization.GetString("common.yes"),
                _localization.GetString("common.cancel"));
            if (!confirmed) return;

            try
            {
                if (await _store.DeleteAsync(message))
                    _messages.Remove(message);
                else
                    await AppPlatform.AlertAsync(this,
                        _localization.GetString("common.error"),
                        _localization.GetString("messages.delete_error"),
                        _localization.GetString("common.ok"));
            }
            catch (Exception ex)
            {
                await AppPlatform.AlertAsync(this,
                    _localization.GetString("common.error"),
                    $"{_localization.GetString("messages.delete_error")}: {ex.Message}",
                    _localization.GetString("common.ok"));
            }
        }

        /// <summary>Borra de una vez todos los mensajes marcados.</summary>
        private async void OnDeleteSelectedClicked(object? sender, EventArgs e)
        {
            var selected = _messages.Where(m => m.IsSelected).ToList();
            if (selected.Count == 0) return;
            if (!await EnsureCanDeleteAsync()) return;

            var culture = System.Globalization.CultureInfo.CurrentCulture;
            var confirmed = await AppPlatform.AlertAsync(this,
                _localization.GetString("common.delete"),
                string.Format(culture, _localization.GetString("messages.confirm_delete_many"), selected.Count),
                _localization.GetString("common.yes"),
                _localization.GetString("common.cancel"));
            if (!confirmed) return;

            var borrados = 0;
            var error = string.Empty;
            foreach (var message in selected)
            {
                try
                {
                    if (!await _store.DeleteAsync(message)) continue;
                    _messages.Remove(message);
                    borrados++;
                }
                catch (Exception ex)
                {
                    // Se sigue con el resto: un mensaje que falla no tiene por que parar el borrado.
                    error = ex.Message;
                    System.Diagnostics.Debug.WriteLine($"[Messages] DeleteSelected: {ex.Message}");
                }
            }

            LeaveSelectionMode();

            if (borrados < selected.Count)
            {
                var detalle = string.Format(culture,
                    _localization.GetString("messages.delete_partial"), borrados, selected.Count);
                await AppPlatform.AlertAsync(this,
                    _localization.GetString("common.error"),
                    error.Length > 0 ? $"{detalle} ({error})" : detalle,
                    _localization.GetString("common.ok"));
            }
        }

        /// <summary>Borrar del proveedor del sistema solo funciona siendo la app de SMS por defecto.</summary>
        private async Task<bool> EnsureCanDeleteAsync()
        {
            if (_store.IsDefaultSmsApp) return true;

            await AppPlatform.AlertAsync(this,
                _localization.GetString("messages.default_title"),
                _localization.GetString("messages.delete_needs_default"),
                _localization.GetString("common.ok"));
            return false;
        }

        private async void OnMakeDefaultClicked(object? sender, EventArgs e)
        {
            try
            {
                await _store.RequestDefaultAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Messages] RequestDefault: {ex.Message}");
            }
            UpdateDefaultAppBanner();
            await LoadAsync();
        }

        private static async Task GoToComposeAsync(string? address)
        {
            // ShellNavigationQueryParameters pasa los valores tal cual, sin codificarlos en la ruta.
            var parameters = new ShellNavigationQueryParameters();
            if (!string.IsNullOrWhiteSpace(address)) parameters["to"] = address;
            await AppPlatform.GoToAsync(nameof(ComposePage), parameters);
        }

        // --------------------------------------------------------------- estado

        /// <summary>El aviso solo aparece si el dispositivo admite el rol y aun no lo tenemos.</summary>
        private void UpdateDefaultAppBanner()
        {
            try
            {
                DefaultAppBanner.IsVisible = _store.IsSupported && _store.CanBeDefault && !_store.IsDefaultSmsApp;
            }
            catch
            {
                DefaultAppBanner.IsVisible = false;
            }
        }

        private void UpdateTabButtons()
        {
            InboxButton.Style = LookupStyle(_showingInbox ? "PrimaryButton" : "OutlineButton");
            SentButton.Style = LookupStyle(_showingInbox ? "OutlineButton" : "PrimaryButton");

            // El icono va blanco sobre el boton relleno e indigo sobre el de contorno.
            InboxButton.ImageSource = _showingInbox ? "ic_inbox_w.png" : "ic_inbox.png";
            SentButton.ImageSource = _showingInbox ? "ic_outbox.png" : "ic_outbox_w.png";
        }

        // ---------------------------------------------------------- pestanas

        /// <summary>Tamano de letra de diseno de las pestanas (el del XAML).</summary>
        private const double TabFontSize = 14;
        private bool _fittingTabs;
        private double _tabsFittedForWidth = -1;

        private void OnTabsSizeChanged(object? sender, EventArgs e)
        {
            if (Math.Abs(TabsGrid.Width - _tabsFittedForWidth) > 0.5)
                FitTabFont();
        }

        /// <summary>
        /// Las dos pestanas van a media fila y en una linea: si con la letra del sistema la palabra
        /// no cabe, se baja la letra de las dos (igual en ambas) en vez de partirla o recortarla.
        /// Se mide en negrita, que es como va la pestana elegida, para que no cambie al alternar.
        /// </summary>
        private void FitTabFont()
        {
            var width = TabsGrid.Width;
            if (_fittingTabs || width <= 0) return;
            _fittingTabs = true;
            try
            {
                _tabsFittedForWidth = width;
                var available = (width - TabsGrid.ColumnSpacing) / 2;
                InboxButton.FontAttributes = FontAttributes.Bold;
                SentButton.FontAttributes = FontAttributes.Bold;
                var fitted = TabFontFitter.Fit(TabFontSize, available, size =>
                {
                    InboxButton.FontSize = size;
                    SentButton.FontSize = size;
                    return Math.Max(NaturalWidth(InboxButton), NaturalWidth(SentButton));
                });
                InboxButton.FontSize = fitted;
                SentButton.FontSize = fitted;
            }
            finally
            {
                // Vuelve la negrita que diga el estilo (solo la pestana elegida).
                InboxButton.ClearValue(Button.FontAttributesProperty);
                SentButton.ClearValue(Button.FontAttributesProperty);
                _fittingTabs = false;
            }
        }

        /// <summary>Ancho del boton en una sola linea, sin limite. Sin handler (pruebas): 0.</summary>
        private static double NaturalWidth(Button button)
            => button.Handler is null ? 0 : button.Measure(double.PositiveInfinity, double.PositiveInfinity).Width;

        private static Style? LookupStyle(string key)
            => Application.Current?.Resources.TryGetValue(key, out var s) == true ? s as Style : null;

        private void OnLanguageChanged(object? sender, EventArgs e)
            => AppPlatform.BeginInvokeOnMainThread(UpdateLocalizedStrings);

        private void UpdateLocalizedStrings()
        {
            Title = _localization.GetString("messages.title");
            InboxButton.Text = _localization.GetString("messages.inbox");
            SentButton.Text = _localization.GetString("messages.sent");
            SelectModeItem.Text = _localization.GetString("messages.select_mode");
            RefreshItem.Text = _localization.GetString("messages.refresh");
            FitTabFont();   // otra palabra, otro ancho
            ComposeButton.Text = _localization.GetString("messages.compose");
            DefaultAppTitle.Text = _localization.GetString("messages.default_title");
            DefaultAppText.Text = _localization.GetString("messages.default_text");
            DefaultAppButton.Text = _localization.GetString("messages.default_button");
            EmptyLabel.Text = _localization.GetString("messages.empty");
            EmptyHintLabel.Text = _localization.GetString(
                _showingInbox ? "messages.empty_inbox_hint" : "messages.empty_sent_hint");
            DeleteSelectedButton.Text = _localization.GetString("messages.delete_selected");
            UpdateSelectionBar();
        }
    }
}
