using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Overlay;

/// <summary>
/// Art eines Auftritts: eingehende Anfrage mit Antwort-Buttons, Reaktion auf eine Antwort, Erinnerung, Nachricht oder
/// Herausforderung zu Schere, Stein, Papier (Hand-Buttons, danach das Ergebnis in derselben Blase) oder zum Mogg-Battle
/// (Annehmen/Kneifen; das Ergebnis zeigt die Arena).
/// </summary>
public enum OverlayMode { Request, Reaction, Reminder, Message, Challenge, Mog }

/// <summary>Ein Auftritt im Overlay.</summary>
/// <param name="Request">Bei Reaktion und Erinnerung: die Anfrage aus Sicht der anderen Person (Absender = wer erscheint).</param>
/// <param name="IsLocal">Test-Anfrage aus dem Debug-Menü: Antworten gehen nicht an den Server.</param>
/// <param name="DemoResponse">Debug „Alle Animationen“: antwortet nach der Landung selbst.</param>
public sealed record OverlayItem(BuddyRequest Request, bool IsLocal = false, ResponseKind? DemoResponse = null)
{
    public OverlayMode Mode { get; init; } = OverlayMode.Request;

    /// <summary>Reaktionsmodus: welche Antwort gezeigt wird.</summary>
    public ResponseKind? Reaction { get; init; }

    /// <summary>Text der Sprechblase; null = Anfragetext.</summary>
    public string? Text { get; init; }

    /// <summary>Schlüssel für Doppelte und Zurückziehen; Reaktionen und Erinnerungen bekommen einen eigenen.</summary>
    public Guid Key { get; init; } = Request.Id;

    public static OverlayItem ForReaction(BuddyRequest request, ResponseKind kind, string text) =>
        new(request) { Mode = OverlayMode.Reaction, Reaction = kind, Text = text, Key = Guid.NewGuid() };

    /// <summary>Nachrichtenmodus: welche Emotion der Avatar spielt.</summary>
    public Emotion? Emotion { get; init; }

    /// <summary>Nachrichtenmodus: GIF in der Sprechblase (Giphy-Id), null = keins.</summary>
    public string? GifId { get; init; }

    /// <summary>Nachrichtenmodus: Bild in der Sprechblase (<see cref="Images"/>), null = keins.</summary>
    public byte[]? Image { get; init; }

    /// <param name="request">Id = Nachrichten-Id: dieselbe Nachricht erscheint nur einmal.</param>
    public static OverlayItem ForMessage(BuddyRequest request, Emotion emotion, string text, string? gifId = null, byte[]? image = null) =>
        new(request) { Mode = OverlayMode.Message, Emotion = emotion, Text = text, GifId = gifId, Image = image };

    public static OverlayItem ForReminder(BuddyRequest request, string text) =>
        new(request) { Mode = OverlayMode.Reminder, Text = text, Key = Guid.NewGuid() };

    /// <param name="request">Id = Id der Herausforderung; Absender = Herausforderer.</param>
    public static OverlayItem ForChallenge(BuddyRequest request, string text, bool isLocal = false) =>
        new(request, isLocal) { Mode = OverlayMode.Challenge, Text = text };

    /// <param name="request">Id = Id der Herausforderung; Absender = Herausforderer.</param>
    /// <param name="image">Foto, mit dem der Herausforderer antritt (in der Sprechblase); null = sein Avatar.</param>
    public static OverlayItem ForMog(BuddyRequest request, string text, bool isLocal = false, byte[]? image = null) =>
        new(request, isLocal) { Mode = OverlayMode.Mog, Text = text, Image = image };

    /// <summary>Beschriftung des „Antworten“-Buttons (z. B. „Revanche“); null = „Antworten“.</summary>
    public string? ReplyLabel { get; init; }

    /// <summary>Was „Antworten“ tut; null = Nachrichten-Dialog an den Absender.</summary>
    public Action? OnReply { get; init; }
}

/// <summary>
/// Warteschlange der Auftritte: immer nur einer gleichzeitig, weitere warten, bis der aktuelle fertig ist.
/// Anfragen haben Vorrang vor Reaktionen und Erinnerungen. Anfragen, die beim Nachrücken nicht mehr offen sind,
/// werden übersprungen. Threadsicher.
/// </summary>
public sealed class OverlayQueue(Action<OverlayItem> show, Func<OverlayItem, bool> stillOpen)
{
    private readonly Lock _lock = new();
    private readonly LinkedList<OverlayItem> _waiting = [];

    public OverlayItem? Current { get; private set; }

    public IReadOnlyList<OverlayItem> Waiting
    {
        get { lock (_lock) return _waiting.ToList(); }
    }

    public void Enqueue(OverlayItem item)
    {
        lock (_lock)
        {
            if (Current?.Key == item.Key || _waiting.Any(w => w.Key == item.Key)) return;
            var firstOther = item.Mode == OverlayMode.Request ? FirstNonRequest() : null;
            if (firstOther is null) _waiting.AddLast(item);
            else _waiting.AddBefore(firstOther, item);
        }
        ShowNextIfIdle();
    }

    private LinkedListNode<OverlayItem>? FirstNonRequest()
    {
        for (var node = _waiting.First; node is not null; node = node.Next)
            if (node.Value.Mode != OverlayMode.Request) return node;
        return null;
    }

    /// <summary>Entfernt eine wartende Anfrage. Liefert true, wenn sie gerade gezeigt wird (dann muss der Auftritt selbst enden).</summary>
    public bool Remove(Guid requestId)
    {
        lock (_lock)
        {
            if (Current?.Key == requestId) return true;
            var node = _waiting.First;
            while (node is not null)
            {
                var next = node.Next;
                if (node.Value.Key == requestId) _waiting.Remove(node);
                node = next;
            }
            return false;
        }
    }

    /// <summary>Der aktuelle Auftritt ist zu Ende; der nächste rückt nach.</summary>
    public void CurrentDone()
    {
        lock (_lock) Current = null;
        ShowNextIfIdle();
    }

    private void ShowNextIfIdle()
    {
        OverlayItem? next = null;
        lock (_lock)
        {
            if (Current is not null) return;
            while (_waiting.First is { } first)
            {
                _waiting.RemoveFirst();
                if (!stillOpen(first.Value)) continue;
                next = first.Value;
                break;
            }
            Current = next;
        }
        if (next is not null) show(next);
    }
}
