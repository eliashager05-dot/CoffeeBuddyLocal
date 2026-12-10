using CoffeeBuddy.Avatar.Rig;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Overlay;

public enum OverlayPhase { Waiting, WalkIn, Idle, Reaction, WalkOut, Done }

/// <summary>
/// Ablauf eines Overlay-Auftritts ohne UI (PLAN.md 5.3): WalkIn von rechts → Idle (ab und zu <c>use</c>) →
/// Reaktion auf den Klick → WalkOut nach rechts. 30 s ohne Klick oder Zurückziehen → direkt WalkOut.
/// Reaktionsmodus (Antwort beim Absender): WalkIn → Reaktion → <see cref="ReactionIdle"/> → WalkOut, ohne Klick.
/// Die Position ist ein ganzzahliger Versatz in physischen Pixeln nach rechts (0 = Ziel, <see cref="WalkDistance"/> = außerhalb).
/// Threadsicher; Ereignisse kommen auf dem Timer-Thread.
/// </summary>
public sealed class OverlayChoreographer : IDisposable
{
    public static readonly TimeSpan WalkDuration = TimeSpan.FromSeconds(1.2);
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan UseMinInterval = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan UseMaxInterval = TimeSpan.FromSeconds(10);

    /// <summary>Reaktionen laufen zwei Durchgänge lang.</summary>
    public const int ReactionCycles = 2;

    private readonly TimeProvider _time;
    private readonly Random _random;
    private readonly Lock _lock = new();
    private ITimer? _phaseTimer, _timeoutTimer, _useTimer;
    private DateTimeOffset _moveStart;
    private TimeSpan _moveDuration;
    private int _moveFrom, _moveTo;

    /// <summary>Reaktionsmodus: kurzes Stehen nach der Reaktion, bevor der Avatar geht.</summary>
    public static readonly TimeSpan ReactionIdle = TimeSpan.FromSeconds(1.5);

    /// <param name="mode">Reaktion: WalkIn → Reaktion → kurze Idle → WalkOut, ohne Klick. Erinnerung: Idle bis <see cref="Dismiss"/> oder Zeitablauf.</param>
    /// <param name="reaction">Im Reaktionsmodus die gezeigte Antwort.</param>
    public OverlayChoreographer(TimeProvider time, int walkDistance, Random? random = null,
        OverlayMode mode = OverlayMode.Request, ResponseKind? reaction = null, Emotion? emotion = null, string? item = null)
    {
        _item = item;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(walkDistance);
        if (mode == OverlayMode.Reaction && reaction is null) throw new ArgumentNullException(nameof(reaction));
        if (mode == OverlayMode.Message && emotion is null) throw new ArgumentNullException(nameof(emotion));
        _emotion = emotion;
        _time = time;
        _random = random ?? Random.Shared;
        WalkDistance = walkDistance;
        Mode = mode;
        _reaction = reaction;
        _moveFrom = _moveTo = walkDistance;
    }

    private readonly ResponseKind? _reaction;
    /// <summary>Gegenstand in der Hand: mit eigener Animation (Lichtschwert, Angel) dauert ein Durchgang anders.</summary>
    private readonly string? _item;
    private readonly Emotion? _emotion;
    /// <summary>Herausforderung: Ergebnis steht fest (<see cref="Resolve"/>).</summary>
    private bool _resolved;

    public OverlayMode Mode { get; }
    public int WalkDistance { get; }
    public OverlayPhase Phase { get; private set; } = OverlayPhase.Waiting;
    public string Animation { get; private set; } = "walk";
    public bool Loop { get; private set; } = true;
    public bool Mirrored { get; private set; }
    /// <summary>Sprechblase und Buttons sichtbar (nur im Idle).</summary>
    public bool BubbleVisible { get; private set; }
    public ResponseKind? Response { get; private set; }
    /// <summary>Endete durch Zeitablauf (Anfrage bleibt offen).</summary>
    public bool TimedOut { get; private set; }
    /// <summary>Herausforderung: Ergebnis wird gezeigt.</summary>
    public bool Resolved
    {
        get { lock (_lock) return _resolved; }
    }

    /// <summary>Zustand oder Animation hat sich geändert.</summary>
    public event Action? Changed;

    /// <summary>Avatar ist hinausgelaufen.</summary>
    public event Action? Finished;

    /// <summary>Aktueller Versatz nach rechts in physischen Pixeln.</summary>
    public int Offset
    {
        get { lock (_lock) return OffsetUnlocked(); }
    }

    /// <summary>Gerade in Bewegung (WalkIn/WalkOut).</summary>
    public bool IsMoving => Phase is OverlayPhase.WalkIn or OverlayPhase.WalkOut;

    public static string ReactionAnimation(ResponseKind kind) => kind switch
    {
        ResponseKind.Accept => "happy",
        ResponseKind.Decline => "sad",
        _ => "wave",
    };

    public static string EmotionAnimation(Emotion emotion) => emotion switch
    {
        Emotion.Happy => "happy",
        Emotion.Sad => "sad",
        Emotion.Backflip => "backflip",
        Emotion.Karate => "karate",
        Emotion.Dance => "dance",
        Emotion.Spin => "spin",
        _ => "wave",
    };

    /// <summary>Dauer eines Durchgangs einer Rig-Animation.</summary>
    public static TimeSpan AnimationLength(string anim, string? item = null)
    {
        var info = RigCatalog.AnimOf(anim, item);
        return TimeSpan.FromSeconds((double)info.FrameCount / info.Fps);
    }

    public void Start()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Waiting) return;
            Phase = OverlayPhase.WalkIn;
            SetAnim("walk", loop: true, mirrored: false);
            MoveTo(0, WalkDuration);
            _phaseTimer = Once(WalkDuration, Land);
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Mogg-Battle: nehme ich an, fährt sich der Herausforderer siegessicher über die Jawline; kneife ich, tanzt er.
    /// </summary>
    public static string MogReaction(ResponseKind kind) => kind == ResponseKind.Accept ? "mog" : "dance";

    /// <summary>Klick auf einen Antwort-Button (bei einer Herausforderung nur „Ablehnen“). Nur im Idle wirksam.</summary>
    public bool Respond(ResponseKind kind)
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Idle || Mode is not (OverlayMode.Request or OverlayMode.Challenge or OverlayMode.Mog) || _resolved) return false;
            StopIdleTimers();
            Phase = OverlayPhase.Reaction;
            Response = kind;
            BubbleVisible = false;
            var anim = Mode == OverlayMode.Mog ? MogReaction(kind) : ReactionAnimation(kind);
            SetAnim(anim, loop: true, mirrored: false);
            _phaseTimer = Once(AnimationLength(anim, _item) * ReactionCycles, BeginWalkOut);
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Herausforderung: Hand gewählt, der Server entscheidet. Der Avatar wartet ohne Zeitablauf, bis <see cref="Resolve"/>
    /// oder <see cref="Withdraw"/> kommt. Nur im Idle wirksam.
    /// </summary>
    public bool Hold()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Idle || Mode != OverlayMode.Challenge || _resolved) return false;
            StopIdleTimers();
        }
        return true;
    }

    /// <summary>
    /// Mogg-Battle: ein Foto wird gewählt (Datei-Dialog) – so lange läuft keine Zeit ab. Danach <see cref="Respond"/>
    /// oder, wenn abgebrochen, <see cref="Resume"/>. Nur im Idle wirksam.
    /// </summary>
    public bool Pause()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Idle || Mode != OverlayMode.Mog) return false;
            StopIdleTimers();
        }
        return true;
    }

    /// <summary>Nach <see cref="Pause"/>: die Zeit läuft wieder von vorn.</summary>
    public void Resume()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Idle || Mode != OverlayMode.Mog) return;
            StopIdleTimers();
            _timeoutTimer = Once(Timeout, OnTimeout);
        }
    }

    /// <summary>
    /// Herausforderung entschieden: der Avatar spielt <paramref name="emotion"/>, die Blase (jetzt mit dem Ergebnis) bleibt
    /// stehen; danach wie bei einer Nachricht bis „OK“ oder Zeitablauf.
    /// </summary>
    public bool Resolve(Emotion emotion)
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Idle || Mode != OverlayMode.Challenge || _resolved) return false;
            StopIdleTimers();
            _resolved = true;
            Phase = OverlayPhase.Reaction;
            var anim = EmotionAnimation(emotion);
            SetAnim(anim, loop: true, mirrored: false);
            _phaseTimer?.Dispose();
            _phaseTimer = Once(AnimationLength(anim, _item) * ReactionCycles, RestAfterMessage);
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Erinnerung, Nachricht oder entschiedene Herausforderung mit „OK“ bestätigt: hinaus. Im Idle dieser Modi wirksam,
    /// bei Nachrichten und Herausforderungen auch während der Emotion.
    /// </summary>
    public bool Dismiss()
    {
        lock (_lock)
        {
            var showsText = Mode == OverlayMode.Message || (Mode == OverlayMode.Challenge && _resolved);
            var idle = Phase == OverlayPhase.Idle && (Mode == OverlayMode.Reminder || showsText);
            var reacting = Phase == OverlayPhase.Reaction && showsText;
            if (!idle && !reacting) return false;
            StopIdleTimers();
        }
        BeginWalkOut();
        return true;
    }

    /// <summary>Anfrage zurückgezogen oder anderweitig beantwortet: ohne Reaktion hinaus.</summary>
    public void Withdraw()
    {
        lock (_lock)
        {
            if (Phase is not (OverlayPhase.WalkIn or OverlayPhase.Idle)) return;
            StopIdleTimers();
            _phaseTimer?.Dispose();
        }
        BeginWalkOut();
    }

    /// <summary>Spielt einmal <c>use</c> (Schluck, Zug, Bissen), falls gerade Idle ohne andere Animation.</summary>
    public void PlayUse()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Idle || Animation != "idle") return;
            _useTimer?.Dispose();
            SetAnim("use", loop: false, mirrored: false);
            _useTimer = Once(AnimationLength("use", _item), EndUse);
        }
        Changed?.Invoke();
    }

    private void Land()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.WalkIn) return;
            BubbleVisible = true;
            if (Mode == OverlayMode.Reaction)
            {
                Phase = OverlayPhase.Reaction;
                Response = _reaction;
                var anim = ReactionAnimation(_reaction!.Value);
                SetAnim(anim, loop: true, mirrored: false);
                _phaseTimer = Once(AnimationLength(anim, _item) * ReactionCycles, RestAfterReaction);
            }
            else if (Mode == OverlayMode.Message)
            {
                Phase = OverlayPhase.Reaction;
                var anim = EmotionAnimation(_emotion!.Value);
                SetAnim(anim, loop: true, mirrored: false);
                _phaseTimer = Once(AnimationLength(anim, _item) * ReactionCycles, RestAfterMessage);
            }
            else
            {
                Phase = OverlayPhase.Idle;
                SetAnim("idle", loop: true, mirrored: false);
                _timeoutTimer = Once(Timeout, OnTimeout);
                // Ohne Gegenstand gibt es nichts zu benutzen.
                if (Mode is not (OverlayMode.Challenge or OverlayMode.Mog)) ScheduleUse();
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Reaktionsmodus: nach der Reaktion kurz stehen bleiben, dann gehen.</summary>
    private void RestAfterReaction()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Reaction) return;
            Phase = OverlayPhase.Idle;
            SetAnim("idle", loop: true, mirrored: false);
            _phaseTimer = Once(ReactionIdle, BeginWalkOut);
        }
        Changed?.Invoke();
    }

    /// <summary>Nachrichtenmodus: nach der Emotion stehen bleiben, bis „OK“ oder Zeitablauf.</summary>
    private void RestAfterMessage()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Reaction) return;
            Phase = OverlayPhase.Idle;
            SetAnim("idle", loop: true, mirrored: false);
            _timeoutTimer = Once(Timeout, OnTimeout);
        }
        Changed?.Invoke();
    }

    private void EndUse()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Idle || Animation != "use") return;
            SetAnim("idle", loop: true, mirrored: false);
            ScheduleUse();
        }
        Changed?.Invoke();
    }

    private void OnTimeout()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.Idle) return;
            TimedOut = true;
            StopIdleTimers();
        }
        BeginWalkOut();
    }

    private void BeginWalkOut()
    {
        lock (_lock)
        {
            if (Phase is OverlayPhase.WalkOut or OverlayPhase.Done) return;
            var from = OffsetUnlocked();
            Phase = OverlayPhase.WalkOut;
            BubbleVisible = false;
            SetAnim("walk", loop: true, mirrored: true);
            var duration = WalkDuration * ((double)(WalkDistance - from) / WalkDistance);
            MoveTo(WalkDistance, duration);
            _phaseTimer?.Dispose();
            _phaseTimer = Once(duration, Finish);
        }
        Changed?.Invoke();
    }

    private void Finish()
    {
        lock (_lock)
        {
            if (Phase != OverlayPhase.WalkOut) return;
            Phase = OverlayPhase.Done;
            DisposeTimers();
        }
        Changed?.Invoke();
        Finished?.Invoke();
    }

    private void ScheduleUse()
    {
        var span = UseMaxInterval - UseMinInterval;
        var due = UseMinInterval + span * _random.NextDouble();
        _useTimer?.Dispose();
        _useTimer = Once(due, PlayUse);
    }

    private void MoveTo(int target, TimeSpan duration)
    {
        _moveFrom = OffsetUnlocked();
        _moveTo = target;
        _moveStart = _time.GetUtcNow();
        _moveDuration = duration;
    }

    private int OffsetUnlocked()
    {
        if (_moveDuration <= TimeSpan.Zero) return _moveTo;
        var t = Math.Clamp((_time.GetUtcNow() - _moveStart) / _moveDuration, 0, 1);
        return _moveFrom + (int)Math.Round((_moveTo - _moveFrom) * t, MidpointRounding.AwayFromZero);
    }

    private void SetAnim(string anim, bool loop, bool mirrored)
    {
        Animation = anim;
        Loop = loop;
        Mirrored = mirrored;
    }

    /// <summary>Einmaliger Timer; mindestens 1 ms, damit er nie synchron im Lock feuert.</summary>
    private ITimer Once(TimeSpan due, Action action) =>
        _time.CreateTimer(_ => action(), null, due < MinDue ? MinDue : due, System.Threading.Timeout.InfiniteTimeSpan);

    private static readonly TimeSpan MinDue = TimeSpan.FromMilliseconds(1);

    private void StopIdleTimers()
    {
        _timeoutTimer?.Dispose();
        _timeoutTimer = null;
        _useTimer?.Dispose();
        _useTimer = null;
    }

    private void DisposeTimers()
    {
        StopIdleTimers();
        _phaseTimer?.Dispose();
        _phaseTimer = null;
    }

    public void Dispose()
    {
        lock (_lock) DisposeTimers();
    }
}
