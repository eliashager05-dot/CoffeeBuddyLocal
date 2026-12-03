using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Rooms;

/// <summary>Ein gemerkter Raum in der Liste.</summary>
public sealed class RoomItem(SavedRoom room, bool isActive, ConnectionStatus? status = null)
{
    public SavedRoom Room { get; } = room;
    public string Name => Room.Name;
    public string ServerUrl => Room.ServerUrl;
    /// <summary>Adresse zum Anzeigen; „lan“ heißt dort „Lokales Netzwerk“.</summary>
    public string ServerText => Lan.LocalNetwork.Is(ServerUrl) ? "Lokales Netzwerk" : ServerUrl;
    public string Code => Room.Code;
    /// <summary>Man ist gerade drin (es können mehrere Räume aktiv sein).</summary>
    public bool IsActive { get; } = isActive;
    /// <summary>Offener Bereich „Alle“: kein Code zum Kopieren, nicht entfernbar (nur verlassbar).</summary>
    public bool IsLobby => Room.IsLobby;
    public bool CanEnter => !IsActive;
    public bool CanExit => IsActive;
    public bool CanCopy => !IsLobby;
    public bool CanRemove => !IsLobby;

    /// <summary>Verbindungszustand eines aktiven Raums, sonst leer.</summary>
    public string StatusText => !IsActive ? "" : status switch
    {
        ConnectionStatus.Connected => "verbunden",
        ConnectionStatus.Connecting => "verbinde …",
        ConnectionStatus.Disconnected => "getrennt",
        _ => "",
    };
}

/// <summary>
/// Raum-Verwaltung: der offene Bereich „Alle“ und gemerkte Räume (betreten, verlassen, Code kopieren, entfernen) sowie ein
/// Formular zum Beitreten oder Erstellen. Man kann in mehreren Räumen gleichzeitig sein; Änderungen gelten sofort
/// (<see cref="ApplyRooms"/>), ohne Neustart. Beim ersten Start (<see cref="IsSetup"/>) fragt das Fenster nur nach dem Server
/// (<see cref="ConnectAsync"/>) und endet mit dem offenen Bereich. Danach lässt sich im Bereich „Verbindung“ wechseln, ob „Alle“
/// im lokalen Netzwerk oder auf einem Server liegt (<see cref="UseLan"/>, <see cref="ConnectServerAsync"/>).
/// Ohne WPF-Abhängigkeiten außer <see cref="ICommand"/>; Rückfragen, Zwischenablage und Verbindungen kommen von außen.
/// </summary>
public sealed class RoomsViewModel : INotifyPropertyChanged
{
    private readonly AppSettings _settings;
    private readonly CommandLine _cli;
    private readonly RoomApi _api;
    private string _serverUrl;
    private bool _creating;
    private string _code = "", _name = "", _createKey = "", _error = "", _setupCode = "", _status = "";
    private bool _busy, _needsCode;
    private SavedRoom? _added;
    private bool _addedCreated;
    private bool _lanSelected;
    private string _connectionServerUrl, _connectionError = "";

    public RoomsViewModel(AppSettings settings, CommandLine cli, RoomApi api, bool isSetup)
    {
        _settings = settings;
        _cli = cli;
        _api = api;
        IsSetup = isSetup;
        // Beim Verwalten schlägt „Raum hinzufügen“ einen echten Server vor, nie „lan“ (dort gibt es keine Räume mit Code).
        _serverUrl = isSetup ? settings.ServerUrl : settings.SuggestedServerUrl;
        _connectionServerUrl = settings.SuggestedServerUrl;
        _lanSelected = settings.IsLan;

        EnterCommand = new RelayCommand(p => { if (p is RoomItem item) Enter(item.Room); });
        ExitCommand = new RelayCommand(p => { if (p is RoomItem item) Exit(item); });
        CopyCodeCommand = new RelayCommand(p => { if (p is RoomItem item) CopyCode(item.Room); });
        RemoveCommand = new RelayCommand(p => { if (p is RoomItem item) Remove(item); });
        SubmitCommand = new RelayCommand(_ => _ = SubmitAsync());
        ConnectCommand = new RelayCommand(_ => _ = ConnectAsync());
        ConnectLanCommand = new RelayCommand(_ => { ServerUrl = Lan.LocalNetwork.ServerUrl; NeedsCode = false; _ = ConnectAsync(); });
        CopyAddedCodeCommand = new RelayCommand(_ => { if (_added is { } room) CopyCode(room); });
        UseAddedCommand = new RelayCommand(_ => { if (_added is { } room) Finish(room); });
        ConnectServerCommand = new RelayCommand(_ => _ = ConnectServerAsync());
        Reload();
    }

    /// <summary>Erster Start: noch kein Raum, das Fenster ist modal und endet mit <see cref="Finished"/>.</summary>
    public bool IsSetup { get; }
    public bool IsManage => !IsSetup;

    public ObservableCollection<RoomItem> Rooms { get; } = [];
    public bool HasRooms => Rooms.Count > 0;

    /// <summary>Fragt nach (Text) und liefert true bei „Ja“. Standard: immer ja (Tests).</summary>
    public Func<string, bool> Confirm { get; init; } = _ => true;
    /// <summary>Legt Text in die Zwischenablage.</summary>
    public Action<string> SetClipboard { get; init; } = _ => { };
    /// <summary>Verbindet bzw. trennt die Räume laut <see cref="AppSettings.ActiveRooms"/> (nach jeder Änderung).</summary>
    public Func<Task> ApplyRooms { get; init; } = () => Task.CompletedTask;
    /// <summary>Verbindungszustand je aktivem Raum (für die Anzeige); null = unbekannt.</summary>
    public Func<SavedRoom, ConnectionStatus?> StatusOf
    {
        get => _statusOf;
        init { _statusOf = value; Reload(); } // die Liste steht schon (Konstruktor), also mit Zuständen neu aufbauen
    }

    private readonly Func<SavedRoom, ConnectionStatus?> _statusOf = _ => null;

    /// <summary>Beim ersten Start: ein Raum ist gewählt, das Fenster kann schließen.</summary>
    public event Action<SavedRoom>? Finished;

    public string ServerUrl { get => _serverUrl; set => Set(ref _serverUrl, value); }
    /// <summary>Erster Start: Raum-Code, nur nötig, wenn der Server keinen offenen Bereich hat (<see cref="NeedsCode"/>).</summary>
    public string SetupCode { get => _setupCode; set => Set(ref _setupCode, value); }
    /// <summary>Erster Start: der Server lässt ohne Code niemanden hinein, also das Code-Feld zeigen.</summary>
    public bool NeedsCode { get => _needsCode; private set => Set(ref _needsCode, value); }
    public string Code { get => _code; set => Set(ref _code, value); }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string CreateKey { get => _createKey; set => Set(ref _createKey, value); }
    public string Error { get => _error; private set => Set(ref _error, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }

    // ---------------------------------------------------------------- Verbindung („Alle“)

    /// <summary>„Alle“ liegt gerade im lokalen Netzwerk.</summary>
    public bool IsLan => _settings.IsLan;

    /// <summary>Umschalter „Lokales Netzwerk“: wechselt sofort (es gibt nichts zu prüfen).</summary>
    public bool IsLanSelected
    {
        get => _lanSelected;
        set { if (value) UseLan(); }
    }

    /// <summary>Umschalter „Server“: zeigt nur das Adressfeld; gewechselt wird erst mit <see cref="ConnectServerCommand"/>.</summary>
    public bool IsServerSelected
    {
        get => !_lanSelected;
        set { if (value) SelectLan(false); }
    }

    public string ConnectionServerUrl
    {
        get => _connectionServerUrl;
        set { Set(ref _connectionServerUrl, value); OnPropertyChanged(nameof(ConnectServerLabel)); }
    }
    public string ConnectionError { get => _connectionError; private set => Set(ref _connectionError, value); }

    /// <summary>Womit „Alle“ gerade verbunden ist.</summary>
    public string ConnectionText => !_settings.IsConfigured ? "Noch keine Verbindung."
        : IsLan ? "Aktuell: Lokales Netzwerk – ihr findet euch automatisch, solange ihr im selben Netzwerk seid (z. B. im Büro-WLAN). Einer von euch ist im Hintergrund Gastgeber."
        : $"Aktuell: Server {_settings.ServerUrl}";

    /// <summary>Server gewählt, aber noch nicht gewechselt: Knopf „Verbinden“ zeigen.</summary>
    public string ConnectServerLabel => !IsLan && SameServer(ConnectionServerUrl) ? "Erneut verbinden" : "Verbinden";

    public ICommand ConnectServerCommand { get; }

    /// <summary>„Dieser PC ist Gastgeber“: die anderen verbinden sich immer hierher (gespeichert, gilt sofort).</summary>
    public bool LanHost
    {
        get => _settings.LanHost;
        set
        {
            if (_settings.LanHost == value) return;
            _settings.LanHost = value;
            Save();
            OnPropertyChanged();
            Status = value
                ? "Dieser PC ist jetzt Gastgeber. Die anderen verbinden sich in den nächsten Sekunden neu."
                : "Gastgeber wird wieder automatisch bestimmt.";
            _ = LanHostChanged();
        }
    }

    /// <summary>Meldet die geänderte Einstellung <see cref="LanHost"/> an das lokale Netzwerk.</summary>
    public Func<Task> LanHostChanged { get; init; } = () => Task.CompletedTask;
    /// <summary>Dieser PC ist gerade Gastgeber im lokalen Netzwerk (für die Anzeige).</summary>
    public Func<bool> IsLanHosting { get; init; } = () => false;

    /// <summary>Im lokalen Netzwerk: wer gerade Gastgeber ist.</summary>
    public string LanHostText => IsLanHosting() ? "Dieser PC ist gerade Gastgeber." : "Gastgeber ist gerade ein anderer PC.";

    /// <summary>„Alle“ ins lokale Netzwerk verlegen. Räume mit Code bleiben, wie sie sind.</summary>
    public void UseLan()
    {
        SelectLan(true);
        if (IsLan && _settings.LobbyActive == true) return;
        SwitchTo(Lan.LocalNetwork.ServerUrl);
        Status = "Verbunden über das lokale Netzwerk.";
    }

    /// <summary>„Alle“ auf den Server <see cref="ConnectionServerUrl"/> verlegen (nach Prüfung des Servers).</summary>
    public async Task ConnectServerAsync()
    {
        if (IsBusy) return;
        ConnectionError = "";
        IsBusy = true;
        try
        {
            var room = await _api.ConnectAsync(ConnectionServerUrl);
            SwitchTo(room.ServerUrl);
            SelectLan(_settings.IsLan); // „lan“ als Adresse eingetippt
            if (!_settings.IsLan)
            {
                ConnectionServerUrl = room.ServerUrl;
                if (ServerUrl.Trim().Length == 0 || Lan.LocalNetwork.Is(ServerUrl)) ServerUrl = room.ServerUrl;
            }
            Status = _settings.IsLan ? "Verbunden über das lokale Netzwerk." : $"Verbunden mit {room.ServerUrl}.";
        }
        catch (RoomApiException ex)
        {
            ConnectionError = ex.CodeRequired
                ? "Dieser Server hat keinen offenen Bereich „Alle“. Tritt unten unter „Raum hinzufügen“ mit einem Raum-Code bei."
                : ex.Message;
            if (ex.CodeRequired) ServerUrl = ConnectionServerUrl;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SwitchTo(string serverUrl)
    {
        _settings.SwitchConnection(serverUrl);
        Save();
        Reload();
        OnConnectionChanged();
        _ = ApplyRooms();
    }

    private void SelectLan(bool lan)
    {
        if (_lanSelected == lan) return;
        _lanSelected = lan;
        ConnectionError = "";
        OnPropertyChanged(nameof(IsLanSelected));
        OnPropertyChanged(nameof(IsServerSelected));
    }

    private bool SameServer(string url)
    {
        try { return string.Equals(RoomApi.CheckUrl(url), _settings.ServerUrl, StringComparison.OrdinalIgnoreCase); }
        catch (RoomApiException) { return false; }
    }

    private void OnConnectionChanged()
    {
        OnPropertyChanged(nameof(IsLan));
        OnPropertyChanged(nameof(ConnectionText));
        OnPropertyChanged(nameof(ConnectServerLabel));
        OnPropertyChanged(nameof(LanHostText));
    }

    // ---------------------------------------------------------------- Raum hinzufügen

    public bool IsJoining
    {
        get => !_creating;
        set { if (value) SetMode(false); }
    }

    public bool IsCreating
    {
        get => _creating;
        set { if (value) SetMode(true); }
    }

    public string SubmitLabel => _creating ? "Erstellen" : "Beitreten";

    public bool IsBusy
    {
        get => _busy;
        private set { Set(ref _busy, value); OnPropertyChanged(nameof(IsIdle)); }
    }

    public bool IsIdle => !_busy;

    /// <summary>Gerade beigetretener oder erstellter Raum (Hinweis-Karte).</summary>
    public SavedRoom? Added
    {
        get => _added;
        private set
        {
            Set(ref _added, value);
            OnPropertyChanged(nameof(HasAdded));
            OnPropertyChanged(nameof(AddedTitle));
            OnPropertyChanged(nameof(AddedText));
            OnPropertyChanged(nameof(AddedCanSwitch));
        }
    }

    public bool HasAdded => _added is not null;
    public bool AddedWasCreated => _addedCreated;
    public string UseAddedLabel => "Los geht's";
    /// <summary>Nur beim ersten Start: mit dem erstellten Raum loslegen. Danach ist man nach Beitreten/Erstellen schon drin.</summary>
    public bool AddedCanSwitch => IsSetup && _added is not null;
    public string AddedTitle => _added is null ? "" : _addedCreated ? $"Raum „{_added.Name}“ erstellt" : $"Raum „{_added.Name}“ beigetreten";
    public string AddedText => _added is null ? "" : _addedCreated
        ? "Gib deinem Team die Server-Adresse und diesen Code. Wer beides hat, kann beitreten. Du findest den Code jederzeit hier wieder."
        : "Du bist jetzt drin – zusätzlich zu deinen anderen Räumen.";

    public ICommand EnterCommand { get; }
    public ICommand ExitCommand { get; }
    public ICommand CopyCodeCommand { get; }
    public ICommand RemoveCommand { get; }
    public ICommand SubmitCommand { get; }
    public ICommand CopyAddedCodeCommand { get; }
    public ICommand UseAddedCommand { get; }
    public ICommand ConnectCommand { get; }
    /// <summary>Erster Start: ohne Server, im lokalen Netzwerk (<see cref="Lan.LocalNetwork"/>).</summary>
    public ICommand ConnectLanCommand { get; }

    /// <summary>Erster Start: Server prüfen und in den offenen Bereich „Alle“ gehen (oder mit Code in einen Raum).</summary>
    public async Task ConnectAsync()
    {
        if (IsBusy) return;
        Error = "";
        IsBusy = true;
        try
        {
            var room = NeedsCode && SetupCode.Trim().Length > 0
                ? await _api.JoinAsync(ServerUrl, SetupCode)
                : await _api.ConnectAsync(ServerUrl);
            Finish(room);
        }
        catch (RoomApiException ex)
        {
            if (ex.CodeRequired) NeedsCode = true;
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Beitreten bzw. Erstellen: der Raum kommt in die Liste und ist sofort aktiv, zusätzlich zu den anderen.
    /// Im Setup endet das Fenster beim Beitreten sofort, beim Erstellen nach „Los geht's“.
    /// </summary>
    public async Task SubmitAsync()
    {
        if (IsBusy) return;
        Error = "";
        IsBusy = true;
        try
        {
            var creating = _creating;
            var room = creating
                ? await _api.CreateAsync(ServerUrl, Name, CreateKey)
                : await _api.JoinAsync(ServerUrl, Code);
            _settings.Remember(room);
            if (!IsSetup) _settings.SetActive(room, true);
            Save();
            _addedCreated = creating;
            OnPropertyChanged(nameof(AddedWasCreated));
            Added = room;
            Code = "";
            Name = "";
            Reload();
            if (IsSetup && !creating) Finish(room);
            else if (!IsSetup) await ApplyRooms();
        }
        catch (RoomApiException ex)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Raum betreten (zusätzlich zu den anderen).</summary>
    public void Enter(SavedRoom room)
    {
        _settings.SetActive(room, true);
        Save();
        Status = $"Du bist jetzt in „{room.Name}“.";
        Reload();
        _ = ApplyRooms();
    }

    /// <summary>Raum verlassen; er bleibt in der Liste. Der letzte aktive Raum bleibt (sonst wäre man nirgends).</summary>
    private void Exit(RoomItem item)
    {
        if (!_settings.IsActive(item.Room)) return;
        if (_settings.ActiveRooms.Count <= 1)
        {
            Status = "Du musst in mindestens einem Raum sein. Betritt erst einen anderen.";
            return;
        }
        _settings.SetActive(item.Room, false);
        Save();
        Status = $"„{item.Name}“ verlassen.";
        Reload();
        _ = ApplyRooms();
    }

    private void Remove(RoomItem item)
    {
        if (item.IsLobby) return;
        var question = item.IsActive
            ? $"Raum „{item.Name}“ verlassen und aus der Liste entfernen?\n\nMit dem Code kannst du später wieder beitreten."
            : $"Raum „{item.Name}“ aus der Liste entfernen?\n\nMit dem Code kannst du später wieder beitreten.";
        if (!Confirm(question)) return;

        var wasActive = _settings.IsActive(item.Room);
        _settings.Forget(item.Room);
        if (_added?.SameAs(item.Room) == true) Added = null;
        Save();
        Status = $"„{item.Name}“ entfernt.";
        Reload();
        if (wasActive) _ = ApplyRooms();
    }

    /// <summary>Erster Start: Raum übernehmen und Fenster schließen.</summary>
    private void Finish(SavedRoom room)
    {
        _settings.UseRoom(room);
        Save();
        Finished?.Invoke(room);
    }

    private void CopyCode(SavedRoom room)
    {
        SetClipboard(room.Code);
        Status = $"Code von „{room.Name}“ kopiert.";
    }

    private void SetMode(bool creating)
    {
        if (_creating == creating) return;
        _creating = creating;
        Error = "";
        OnPropertyChanged(nameof(IsJoining));
        OnPropertyChanged(nameof(IsCreating));
        OnPropertyChanged(nameof(SubmitLabel));
    }

    /// <summary>Liste neu aufbauen (z. B. wenn sich ein Verbindungszustand geändert hat).</summary>
    public void Reload()
    {
        Rooms.Clear();
        if (!IsSetup && _settings.IsConfigured)
        {
            var lobby = _settings.LobbyRoom;
            Rooms.Add(new RoomItem(lobby, lobby.Active, StatusOf(lobby)));
        }
        if (!IsSetup)
            foreach (var room in _settings.Rooms)
                Rooms.Add(new RoomItem(room, room.Active, StatusOf(room)));
        OnPropertyChanged(nameof(HasRooms));
        OnPropertyChanged(nameof(AddedCanSwitch));
        OnPropertyChanged(nameof(LanHostText)); // Gastgeber kann gewechselt haben (Reload kommt bei jeder Zustandsänderung)
    }

    private void Save() => _settings.Save(_cli.DataDir);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
    }
}
