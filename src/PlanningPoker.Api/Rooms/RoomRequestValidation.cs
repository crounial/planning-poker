using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;

namespace PlanningPoker.Api.Rooms;

/// <summary>Validated, normalized input for creating a room.</summary>
internal sealed record ValidCreateRoom(
    string Name,
    string DisplayName,
    DeckKind DeckKind,
    IReadOnlyList<string>? CustomDeck,
    string? Passphrase,
    int TimerSecondsDefault);

/// <summary>Validated, normalized input for joining a room.</summary>
internal sealed record ValidJoinRoom(string DisplayName, ParticipantRole Role, string? Passphrase);

/// <summary>Validated, normalized input for a room's card deck.</summary>
internal sealed record ValidDeck(DeckKind DeckKind, IReadOnlyList<string>? CustomDeck);

/// <summary>Validated title and optional description for adding or editing a story.</summary>
internal sealed record ValidStoryDraft(string Title, string? Description);

/// <summary>Validated duration for starting a countdown.</summary>
internal sealed record ValidStartTimer(int? Seconds);

internal static class RoomRequestValidation
{
    public const int MaxNameLength = 100;
    public const int MaxDisplayNameLength = 50;
    public const int MinPassphraseLength = 4;
    public const int MaxPassphraseLength = 100;
    public const int MinCustomCards = 2;
    public const int MaxCustomCards = 20;
    public const int MaxCardLength = 32;
    public const int MaxTimerSeconds = 3600;
    public const int MaxStoryTitleLength = 200;
    public const int MaxStoryDescriptionLength = 4000;

    public static bool TryValidate(
        CreateRoomRequest? request,
        out ValidCreateRoom? valid,
        out Dictionary<string, string[]> errors)
    {
        errors = [];
        valid = null;
        if (request is null)
        {
            errors[""] = ["A JSON request body is required."];
            return false;
        }

        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > MaxNameLength || name.Any(char.IsControl))
        {
            errors[nameof(request.Name)] = [$"Name is required and must be at most {MaxNameLength} characters."];
        }

        var displayName = ValidateDisplayName(request.DisplayName, nameof(request.DisplayName), errors);

        ValidDeck? deck = null;
        if (!TryValidateDeck(request.DeckKind, request.CustomDeck, requireKind: false, out deck, out var deckErrors))
        {
            foreach (var (key, messages) in deckErrors)
            {
                errors[key] = messages;
            }
        }

        var passphrase = ValidatePassphrase(request.Passphrase, nameof(request.Passphrase), errors);

        var timer = request.TimerSecondsDefault ?? 0;
        if (timer is < 0 or > MaxTimerSeconds)
        {
            errors[nameof(request.TimerSecondsDefault)] = [$"TimerSecondsDefault must be between 0 and {MaxTimerSeconds}."];
        }

        if (errors.Count > 0)
        {
            return false;
        }

        valid = new ValidCreateRoom(name, displayName!, deck!.DeckKind, deck.CustomDeck, passphrase, timer);
        return true;
    }

    public static bool TryValidate(
        JoinRoomRequest? request,
        out ValidJoinRoom? valid,
        out Dictionary<string, string[]> errors)
    {
        errors = [];
        valid = null;
        if (request is null)
        {
            errors[""] = ["A JSON request body is required."];
            return false;
        }

        var displayName = ValidateDisplayName(request.DisplayName, nameof(request.DisplayName), errors);

        var role = request.Role ?? ParticipantRole.Voter;
        if (role == ParticipantRole.Facilitator)
        {
            errors[nameof(request.Role)] = ["Role must be Voter or Observer."];
        }

        // Not length-limited to the creation rules: a wrong passphrase is a 403, not a validation error.
        var passphrase = string.IsNullOrEmpty(request.Passphrase) ? null : request.Passphrase;
        if (passphrase is { Length: > MaxPassphraseLength })
        {
            errors[nameof(request.Passphrase)] = [$"Passphrase must be at most {MaxPassphraseLength} characters."];
        }

        if (errors.Count > 0)
        {
            return false;
        }

        valid = new ValidJoinRoom(displayName!, role, passphrase);
        return true;
    }


    /// <summary>
    /// Validates a deck change or the deck fields of a create-room request.
    /// When <paramref name="requireKind"/> is true, <paramref name="deckKind"/> must be sent (a change);
    /// otherwise it defaults to Fibonacci (creating a room).
    /// </summary>
    public static bool TryValidateDeck(
        DeckKind? deckKind,
        IReadOnlyList<string>? customDeck,
        bool requireKind,
        out ValidDeck? valid,
        out Dictionary<string, string[]> errors)
    {
        errors = [];
        valid = null;
        if (requireKind && deckKind is null)
        {
            errors["DeckKind"] = ["DeckKind is required."];
            return false;
        }

        var kind = deckKind ?? DeckKind.Fibonacci;
        List<string>? cards = null;
        if (kind == DeckKind.Custom)
        {
            cards = ValidateCustomDeck(customDeck, errors);
        }
        else if (customDeck is { Count: > 0 })
        {
            errors["CustomDeck"] = ["CustomDeck is only allowed when DeckKind is Custom."];
        }

        if (errors.Count > 0)
        {
            return false;
        }

        valid = new ValidDeck(kind, cards);
        return true;
    }

    private static string? ValidateDisplayName(string? value, string field, Dictionary<string, string[]> errors)
    {
        var displayName = (value ?? string.Empty).Trim();
        if (displayName.Length is 0 or > MaxDisplayNameLength || displayName.Any(char.IsControl))
        {
            errors[field] = [$"DisplayName is required and must be at most {MaxDisplayNameLength} characters."];
            return null;
        }

        return displayName;
    }

    private static string? ValidatePassphrase(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.Length is < MinPassphraseLength or > MaxPassphraseLength)
        {
            errors[field] = [$"Passphrase must be {MinPassphraseLength} to {MaxPassphraseLength} characters when set."];
            return null;
        }

        return value;
    }

    private static List<string>? ValidateCustomDeck(IReadOnlyList<string>? deck, Dictionary<string, string[]> errors)
    {
        const string field = "CustomDeck";
        if (deck is null || deck.Count < MinCustomCards || deck.Count > MaxCustomCards)
        {
            errors[field] = [$"CustomDeck needs {MinCustomCards} to {MaxCustomCards} cards when DeckKind is Custom."];
            return null;
        }

        var stored = new List<string>();
        var labels = new List<string>();
        foreach (var entry in deck)
        {
            if (!Decks.TryParse(entry, out var card, out var written, out var error))
            {
                errors[field] = [error ?? $"Each card must be 1 to {MaxCardLength} characters."];
                return null;
            }

            stored.Add(written);
            labels.Add(card.Label);
        }

        if (labels.Distinct(StringComparer.OrdinalIgnoreCase).Count() != labels.Count)
        {
            errors[field] = ["Cards must be distinct (ignoring case)."];
            return null;
        }

        return stored;
    }

    public static bool TryValidate(StoryDraftRequest? request, out ValidStoryDraft? valid, out Dictionary<string, string[]> errors)
    {
        errors = [];
        valid = null;
        if (request is null)
        {
            errors[""] = ["A JSON request body is required."];
            return false;
        }

        var title = ValidateStoryTitle(request.Title, nameof(request.Title), errors);
        var description = ValidateStoryDescription(request.Description, nameof(request.Description), errors);
        if (errors.Count > 0)
        {
            return false;
        }

        valid = new ValidStoryDraft(title!, description);
        return true;
    }

    public static bool TryValidate(
        ReorderStoriesRequest? request,
        IReadOnlyCollection<Guid> existingIds,
        out IReadOnlyList<Guid>? order,
        out Dictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(existingIds);
        errors = [];
        order = null;
        if (request is null)
        {
            errors[""] = ["A JSON request body is required."];
            return false;
        }

        var ids = request.StoryIds ?? [];
        if (ids.Count != existingIds.Count
            || ids.Distinct().Count() != ids.Count
            || ids.Except(existingIds).Any()
            || existingIds.Except(ids).Any())
        {
            errors[nameof(request.StoryIds)] =
                ["StoryIds must list every story in the room exactly once."];
            return false;
        }

        order = [.. ids];
        return true;
    }

    internal static string? ValidateStoryTitle(string? raw, string field, Dictionary<string, string[]> errors)
    {
        var title = (raw ?? string.Empty).Trim();
        if (title.Length is 0 or > MaxStoryTitleLength || title.Any(char.IsControl))
        {
            errors[field] = [$"Title is required and must be at most {MaxStoryTitleLength} characters."];
            return null;
        }

        return title;
    }

    internal static string? ValidateStoryDescription(string? raw, string field, Dictionary<string, string[]> errors)
    {
        if (raw is null)
        {
            return null;
        }

        var description = raw.Trim();
        if (description.Length == 0)
        {
            return null;
        }

        if (description.Length > MaxStoryDescriptionLength || description.Any(char.IsControl))
        {
            errors[field] = [$"Description must be at most {MaxStoryDescriptionLength} characters."];
            return null;
        }

        return description;
    }

    /// <summary>Validates a start-timer body. An omitted duration is allowed; the service uses the room default.</summary>
    internal static bool TryValidateStartTimer(
        StartTimerRequest? request,
        out ValidStartTimer? valid,
        out Dictionary<string, string[]> errors)
    {
        valid = null;
        errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (request?.Seconds is int seconds)
        {
            if (seconds is < RoomTimer.MinSeconds or > RoomTimer.MaxSeconds)
            {
                errors[nameof(StartTimerRequest.Seconds)] =
                    [$"Seconds must be between {RoomTimer.MinSeconds} and {RoomTimer.MaxSeconds}."];
                return false;
            }

            valid = new ValidStartTimer(seconds);
            return true;
        }

        valid = new ValidStartTimer(null);
        return true;
    }
}
