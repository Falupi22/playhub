using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PlayHub.Api.Auth;
using PlayHub.Api.Data;
using PlayHub.Api.Rooms;

namespace PlayHub.Api.Social;

public enum Relation
{
    None,
    Friend,
    /// <summary>You sent them a request.</summary>
    Outgoing,
    /// <summary>They sent you a request.</summary>
    Incoming,
}

public sealed record PlayerCard(Guid Id, string Name, string? Username, string? AvatarUrl, bool Online);
public sealed record SearchResult(Guid Id, string Name, string? Username, string? AvatarUrl, Relation Relation);
public sealed record FriendView(Guid Id, string Name, string? Username, string? AvatarUrl, bool Online, string? InRoomGame, DateTimeOffset Since, int Unread);
public sealed record RequestView(Guid UserId, string Name, string? Username, string? AvatarUrl, DateTimeOffset SentAt);
public sealed record FriendsView(IReadOnlyList<FriendView> Friends, IReadOnlyList<RequestView> Incoming, IReadOnlyList<RequestView> Outgoing);
public sealed record DirectMessageView(long Id, Guid FromId, Guid ToId, string Text, DateTimeOffset SentAt, bool Read);
public sealed record PartyView(Guid Id, string Name, Guid OwnerId, IReadOnlyList<PlayerCard> Members, int Unread, DateTimeOffset CreatedAt);
public sealed record PartyMessageView(long Id, Guid PartyId, Guid? UserId, string? Name, string Text, DateTimeOffset SentAt);
public sealed record GameInvite(Guid FromId, string FromName, string Code, string GameType, string? RoomName, int Players, int MaxPlayers, bool Playing, string? PartyName);

/// <summary>A rule was broken (not a friend, too many requests…): shown to the player as is.</summary>
public sealed class SocialException(string message, int status = StatusCodes.Status400BadRequest) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Friends, private messages, parties and game invites. Everything is stored in the database; changes are pushed to the
/// affected players over the game hub (Clients.User uses the signed-in user id), and clients then refetch.
/// </summary>
public sealed class SocialService(AppDbContext db, IHubContext<GameHub> hub, ConnectionRegistry connections, RoomService rooms)
{
    public const int MaxFriends = 200;
    public const int MaxPendingOutgoing = 30;
    public const int MaxPartiesPerUser = 10;
    public const int MaxPartyMembers = 12;
    public const int MaxPartyName = 32;
    public const int MaxMessage = 500;
    public const int PageSize = 50;

    // ---------------------------------------------------------------- search

    /// <summary>
    /// Text with "@" is an email and must match exactly (so addresses can't be guessed letter by letter); anything else
    /// is matched against names. Deleted and banned players are never shown.
    /// </summary>
    public async Task<IReadOnlyList<SearchResult>> SearchAsync(Guid me, string query, CancellationToken ct)
    {
        var q = query.Trim();
        if (q.Length < 2 || q.Length > 256) return [];
        var users = db.Users.AsNoTracking().Where(u => u.Id != me && u.DeletedAt == null && !u.IsBanned);
        if (q.StartsWith('@'))
        {
            // @handle: usernames starting with the text, the exact one first.
            var handle = Usernames.Normalize(q);
            if (handle.Length == 0) return [];
            users = users.Where(u => u.Username != null && u.Username.StartsWith(handle))
                .OrderBy(u => u.Username == handle ? 0 : 1).ThenBy(u => u.Username);
        }
        else if (q.Contains('@'))
        {
            // An email only ever matches exactly, and is never shown back.
            var email = UserService.NormalizeEmail(q);
            users = users.Where(u => u.NormalizedEmail == email);
        }
        else
        {
            // Plain text: a username starting with it, or a display name containing it. Exact matches first.
            var name = UserService.NormalizeName(q);
            var handle = Usernames.Normalize(q);
            users = users.Where(u => (u.Username != null && u.Username.StartsWith(handle)) || (u.NormalizedName != null && u.NormalizedName.Contains(name)))
                .OrderBy(u => u.Username == handle ? 0
                    : u.NormalizedName == name ? 1
                    : (u.Username != null && u.Username.StartsWith(handle)) || (u.NormalizedName != null && u.NormalizedName.StartsWith(name)) ? 2
                    : 3)
                .ThenBy(u => u.Username == null).ThenBy(u => u.Username).ThenBy(u => u.NormalizedName);
        }
        var found = await users.Take(10).Select(u => new { u.Id, u.DisplayName, u.Username, u.AvatarUrl }).ToListAsync(ct);
        var relations = await RelationsAsync(me, found.Select(f => f.Id), ct);
        return found.Select(f => new SearchResult(f.Id, f.DisplayName, f.Username, f.AvatarUrl, relations.GetValueOrDefault(f.Id))).ToList();
    }

    private async Task<Dictionary<Guid, Relation>> RelationsAsync(Guid me, IEnumerable<Guid> others, CancellationToken ct)
    {
        var keys = others.Select(o => Friendship.KeyFor(me, o)).ToList();
        var rows = await db.Friendships.AsNoTracking().Where(f => keys.Contains(f.PairKey)).ToListAsync(ct);
        return rows.ToDictionary(
            f => f.RequesterId == me ? f.AddresseeId : f.RequesterId,
            f => f.Status == FriendshipStatus.Accepted ? Relation.Friend : f.RequesterId == me ? Relation.Outgoing : Relation.Incoming);
    }

    // ---------------------------------------------------------------- friends

    public async Task<FriendsView> GetFriendsAsync(Guid me, CancellationToken ct)
    {
        var rows = await db.Friendships.AsNoTracking()
            .Where(f => f.RequesterId == me || f.AddresseeId == me)
            .Select(f => new { f.RequesterId, f.AddresseeId, f.Status, f.CreatedAt, f.AcceptedAt })
            .ToListAsync(ct);
        var otherIds = rows.Select(r => r.RequesterId == me ? r.AddresseeId : r.RequesterId).ToList();
        var people = await db.Users.AsNoTracking().Where(u => otherIds.Contains(u.Id) && u.DeletedAt == null)
            .Select(u => new { u.Id, u.DisplayName, u.Username, u.AvatarUrl }).ToDictionaryAsync(u => u.Id, ct);
        var unread = await db.DirectMessages.AsNoTracking().Where(m => m.ToId == me && m.ReadAt == null)
            .GroupBy(m => m.FromId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        var friends = new List<FriendView>();
        var incoming = new List<RequestView>();
        var outgoing = new List<RequestView>();
        foreach (var r in rows)
        {
            var otherId = r.RequesterId == me ? r.AddresseeId : r.RequesterId;
            if (!people.TryGetValue(otherId, out var p)) continue;
            if (r.Status == FriendshipStatus.Accepted)
            {
                var online = connections.IsOnline(otherId);
                friends.Add(new FriendView(p.Id, p.DisplayName, p.Username, p.AvatarUrl, online, online ? rooms.CurrentGameOf(otherId) : null,
                    r.AcceptedAt ?? r.CreatedAt, unread.GetValueOrDefault(otherId)));
            }
            else if (r.RequesterId == me) outgoing.Add(new RequestView(p.Id, p.DisplayName, p.Username, p.AvatarUrl, r.CreatedAt));
            else incoming.Add(new RequestView(p.Id, p.DisplayName, p.Username, p.AvatarUrl, r.CreatedAt));
        }
        return new FriendsView(
            friends.OrderByDescending(f => f.Online).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            incoming.OrderByDescending(r => r.SentAt).ToList(),
            outgoing.OrderByDescending(r => r.SentAt).ToList());
    }

    /// <summary>Sends a request. If they already asked you, this accepts theirs instead.</summary>
    public async Task<Relation> RequestAsync(Guid me, Guid other, CancellationToken ct)
    {
        if (me == other) throw new SocialException("You can't befriend yourself.");
        var target = await db.Users.AsNoTracking().AnyAsync(u => u.Id == other && u.DeletedAt == null && !u.IsBanned, ct);
        if (!target) throw new SocialException("Player not found.", StatusCodes.Status404NotFound);

        var key = Friendship.KeyFor(me, other);
        var existing = await db.Friendships.FirstOrDefaultAsync(f => f.PairKey == key, ct);
        if (existing is not null)
        {
            if (existing.Status == FriendshipStatus.Accepted) return Relation.Friend;
            if (existing.RequesterId == me) return Relation.Outgoing;
            return await AcceptAsync(me, other, ct);
        }
        if (await db.Friendships.CountAsync(f => f.RequesterId == me && f.Status == FriendshipStatus.Pending, ct) >= MaxPendingOutgoing)
            throw new SocialException($"You have {MaxPendingOutgoing} requests waiting for an answer. Wait for some replies first.");
        await EnsureRoomForFriendAsync(me, ct);

        db.Friendships.Add(new Friendship { PairKey = key, RequesterId = me, AddresseeId = other });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Relation.Outgoing; // a double click; the first request counted
        }
        await PushAsync([me, other], "FriendsChanged");
        return Relation.Outgoing;
    }

    public async Task<Relation> AcceptAsync(Guid me, Guid other, CancellationToken ct)
    {
        var key = Friendship.KeyFor(me, other);
        var request = await db.Friendships.FirstOrDefaultAsync(f => f.PairKey == key, ct)
                      ?? throw new SocialException("That request no longer exists.", StatusCodes.Status404NotFound);
        if (request.Status == FriendshipStatus.Accepted) return Relation.Friend;
        // Only the player who received the request can accept it.
        if (request.AddresseeId != me) throw new SocialException("Wait for them to accept your request.", StatusCodes.Status409Conflict);
        await EnsureRoomForFriendAsync(me, ct);
        await EnsureRoomForFriendAsync(other, ct);
        request.Status = FriendshipStatus.Accepted;
        request.AcceptedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await PushAsync([me, other], "FriendsChanged");
        return Relation.Friend;
    }

    /// <summary>Declines a request you received, cancels one you sent, or unfriends. Parties are not changed.</summary>
    public async Task RemoveAsync(Guid me, Guid other, CancellationToken ct)
    {
        var key = Friendship.KeyFor(me, other);
        var removed = await db.Friendships.Where(f => f.PairKey == key).ExecuteDeleteAsync(ct);
        if (removed > 0) await PushAsync([me, other], "FriendsChanged");
    }

    private async Task EnsureRoomForFriendAsync(Guid userId, CancellationToken ct)
    {
        var count = await db.Friendships.CountAsync(f => (f.RequesterId == userId || f.AddresseeId == userId) && f.Status == FriendshipStatus.Accepted, ct);
        if (count >= MaxFriends) throw new SocialException($"A player can have at most {MaxFriends} friends.");
    }

    public Task<bool> AreFriendsAsync(Guid a, Guid b, CancellationToken ct)
    {
        var key = Friendship.KeyFor(a, b);
        return db.Friendships.AnyAsync(f => f.PairKey == key && f.Status == FriendshipStatus.Accepted, ct);
    }

    private async Task<List<Guid>> FriendIdsAsync(Guid me, CancellationToken ct) =>
        await db.Friendships.AsNoTracking()
            .Where(f => (f.RequesterId == me || f.AddresseeId == me) && f.Status == FriendshipStatus.Accepted)
            .Select(f => f.RequesterId == me ? f.AddresseeId : f.RequesterId)
            .ToListAsync(ct);

    // ---------------------------------------------------------------- private messages

    public async Task<IReadOnlyList<DirectMessageView>> ConversationAsync(Guid me, Guid friend, long? before, CancellationToken ct)
    {
        if (!await AreFriendsAsync(me, friend, ct)) throw new SocialException("You can only chat with friends.", StatusCodes.Status403Forbidden);
        var q = db.DirectMessages.AsNoTracking().Where(m => (m.FromId == me && m.ToId == friend) || (m.FromId == friend && m.ToId == me));
        if (before is { } b) q = q.Where(m => m.Id < b);
        var page = await q.OrderByDescending(m => m.Id).Take(PageSize)
            .Select(m => new DirectMessageView(m.Id, m.FromId, m.ToId, m.Text, m.SentAt, m.ReadAt != null)).ToListAsync(ct);
        page.Reverse();
        return page;
    }

    public async Task<DirectMessageView> SendDirectAsync(Guid me, Guid friend, string text, CancellationToken ct)
    {
        var clean = Clean(text);
        if (!await AreFriendsAsync(me, friend, ct)) throw new SocialException("You can only chat with friends.", StatusCodes.Status403Forbidden);
        var message = new DirectMessage { FromId = me, ToId = friend, Text = clean };
        db.DirectMessages.Add(message);
        await db.SaveChangesAsync(ct);
        var view = new DirectMessageView(message.Id, me, friend, clean, message.SentAt, false);
        await hub.Clients.Users([me.ToString(), friend.ToString()]).SendAsync("DirectMessage", view, ct);
        return view;
    }

    public async Task MarkReadAsync(Guid me, Guid friend, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var changed = await db.DirectMessages.Where(m => m.FromId == friend && m.ToId == me && m.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ReadAt, now), ct);
        if (changed > 0) await PushAsync([me], "FriendsChanged");
    }

    // ---------------------------------------------------------------- parties

    public async Task<IReadOnlyList<PartyView>> PartiesAsync(Guid me, CancellationToken ct)
    {
        var parties = await db.Parties.AsNoTracking()
            .Where(p => p.Members.Any(m => m.UserId == me))
            .Select(p => new
            {
                p.Id, p.Name, p.OwnerId, p.CreatedAt,
                Members = p.Members.OrderBy(m => m.JoinedAt).Select(m => m.UserId).ToList(),
                LastRead = p.Members.Where(m => m.UserId == me).Select(m => m.LastReadMessageId).First(),
            })
            .OrderBy(p => p.CreatedAt)
            .ToListAsync(ct);
        var ids = parties.SelectMany(p => p.Members).Distinct().ToList();
        var people = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Username, u.AvatarUrl }).ToDictionaryAsync(u => u.Id, ct);
        var partyIds = parties.Select(p => p.Id).ToList();
        var latest = await db.PartyMessages.AsNoTracking().Where(m => partyIds.Contains(m.PartyId) && m.UserId != me)
            .Select(m => new { m.PartyId, m.Id }).ToListAsync(ct);
        return parties.Select(p => new PartyView(
            p.Id, p.Name, p.OwnerId,
            p.Members.Where(people.ContainsKey).Select(id => new PlayerCard(id, people[id].DisplayName, people[id].Username, people[id].AvatarUrl, connections.IsOnline(id))).ToList(),
            latest.Count(m => m.PartyId == p.Id && m.Id > p.LastRead),
            p.CreatedAt)).ToList();
    }

    public async Task<Guid> CreatePartyAsync(Guid me, string name, IReadOnlyCollection<Guid> memberIds, CancellationToken ct)
    {
        var clean = CleanName(name);
        if (await db.PartyMembers.CountAsync(m => m.UserId == me, ct) >= MaxPartiesPerUser)
            throw new SocialException($"You can be in at most {MaxPartiesPerUser} parties. Leave one first.");
        var friends = (await FriendIdsAsync(me, ct)).ToHashSet();
        var members = memberIds.Distinct().Where(id => id != me).ToList();
        if (members.Any(id => !friends.Contains(id))) throw new SocialException("You can only add your friends to a party.");
        if (members.Count + 1 > MaxPartyMembers) throw new SocialException($"A party has at most {MaxPartyMembers} members.");

        var party = new Party { Name = clean, OwnerId = me };
        party.Members.Add(new PartyMember { UserId = me });
        foreach (var id in members) party.Members.Add(new PartyMember { UserId = id });
        db.Parties.Add(party);
        await db.SaveChangesAsync(ct);
        await SystemLineAsync(party.Id, $"{await NameOfAsync(me, ct)} created the party.", ct);
        await PushAsync(party.Members.Select(m => m.UserId), "PartiesChanged");
        return party.Id;
    }

    public async Task RenamePartyAsync(Guid me, Guid partyId, string name, CancellationToken ct)
    {
        var party = await db.Parties.FirstOrDefaultAsync(p => p.Id == partyId, ct) ?? throw NotFound();
        if (party.OwnerId != me) throw new SocialException("Only the party leader can rename it.", StatusCodes.Status403Forbidden);
        party.Name = CleanName(name);
        await db.SaveChangesAsync(ct);
        await PushAsync(await MemberIdsAsync(partyId, ct), "PartiesChanged");
    }

    /// <summary>Any member can add one of their own friends.</summary>
    public async Task AddPartyMemberAsync(Guid me, Guid partyId, Guid userId, CancellationToken ct)
    {
        var members = await MemberIdsAsync(partyId, ct);
        if (!members.Contains(me)) throw NotFound();
        if (members.Contains(userId)) return;
        if (!await AreFriendsAsync(me, userId, ct)) throw new SocialException("You can only add your friends to a party.");
        if (members.Count >= MaxPartyMembers) throw new SocialException($"A party has at most {MaxPartyMembers} members.");
        if (await db.PartyMembers.CountAsync(m => m.UserId == userId, ct) >= MaxPartiesPerUser)
            throw new SocialException($"They are already in {MaxPartiesPerUser} parties.");
        db.PartyMembers.Add(new PartyMember { PartyId = partyId, UserId = userId });
        await db.SaveChangesAsync(ct);
        await SystemLineAsync(partyId, $"{await NameOfAsync(me, ct)} added {await NameOfAsync(userId, ct)}.", ct);
        await PushAsync([.. members, userId], "PartiesChanged");
    }

    /// <summary>Leave (userId = me) or, as the leader, remove someone. The last one out deletes the party.</summary>
    public async Task RemovePartyMemberAsync(Guid me, Guid partyId, Guid userId, CancellationToken ct)
    {
        var party = await db.Parties.Include(p => p.Members).FirstOrDefaultAsync(p => p.Id == partyId, ct) ?? throw NotFound();
        if (party.Members.All(m => m.UserId != me)) throw NotFound();
        if (userId != me && party.OwnerId != me) throw new SocialException("Only the party leader can remove members.", StatusCodes.Status403Forbidden);
        var member = party.Members.FirstOrDefault(m => m.UserId == userId);
        if (member is null) return;
        var everyone = party.Members.Select(m => m.UserId).ToList();

        party.Members.Remove(member);
        if (party.Members.Count == 0)
        {
            db.Parties.Remove(party);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            if (party.OwnerId == userId) party.OwnerId = party.Members.OrderBy(m => m.JoinedAt).First().UserId;
            await db.SaveChangesAsync(ct);
            var line = userId == me ? $"{await NameOfAsync(me, ct)} left." : $"{await NameOfAsync(me, ct)} removed {await NameOfAsync(userId, ct)}.";
            await SystemLineAsync(partyId, line, ct);
        }
        await PushAsync(everyone, "PartiesChanged");
    }

    public async Task<IReadOnlyList<PartyMessageView>> PartyMessagesAsync(Guid me, Guid partyId, long? before, CancellationToken ct)
    {
        var member = await db.PartyMembers.FirstOrDefaultAsync(m => m.PartyId == partyId && m.UserId == me, ct) ?? throw NotFound();
        var q = db.PartyMessages.AsNoTracking().Where(m => m.PartyId == partyId);
        if (before is { } b) q = q.Where(m => m.Id < b);
        var page = await q.OrderByDescending(m => m.Id).Take(PageSize).ToListAsync(ct);
        page.Reverse();
        var names = await NamesAsync(page.Where(m => m.UserId != null).Select(m => m.UserId!.Value), ct);
        if (before is null && page.Count > 0 && page[^1].Id > member.LastReadMessageId)
        {
            member.LastReadMessageId = page[^1].Id;
            await db.SaveChangesAsync(ct);
        }
        return page.Select(m => ToView(m, names)).ToList();
    }

    public async Task<PartyMessageView> SendPartyMessageAsync(Guid me, Guid partyId, string text, CancellationToken ct)
    {
        var clean = Clean(text);
        var members = await MemberIdsAsync(partyId, ct);
        if (!members.Contains(me)) throw NotFound();
        var message = new PartyMessage { PartyId = partyId, UserId = me, Text = clean };
        db.PartyMessages.Add(message);
        await db.SaveChangesAsync(ct);
        await db.PartyMembers.Where(m => m.PartyId == partyId && m.UserId == me)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastReadMessageId, message.Id), ct);
        var view = ToView(message, await NamesAsync([me], ct));
        await hub.Clients.Users(members.Select(m => m.ToString()).ToList()).SendAsync("PartyMessage", view, ct);
        return view;
    }

    public async Task MarkPartyReadAsync(Guid me, Guid partyId, CancellationToken ct)
    {
        var last = await db.PartyMessages.Where(m => m.PartyId == partyId).MaxAsync(m => (long?)m.Id, ct) ?? 0;
        await db.PartyMembers.Where(m => m.PartyId == partyId && m.UserId == me && m.LastReadMessageId < last)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastReadMessageId, last), ct);
    }

    private async Task SystemLineAsync(Guid partyId, string text, CancellationToken ct)
    {
        var message = new PartyMessage { PartyId = partyId, Text = text };
        db.PartyMessages.Add(message);
        await db.SaveChangesAsync(ct);
        var members = await MemberIdsAsync(partyId, ct);
        await hub.Clients.Users(members.Select(m => m.ToString()).ToList()).SendAsync("PartyMessage", ToView(message, new Dictionary<Guid, string>()), ct);
    }

    private Task<List<Guid>> MemberIdsAsync(Guid partyId, CancellationToken ct) =>
        db.PartyMembers.AsNoTracking().Where(m => m.PartyId == partyId).Select(m => m.UserId).ToListAsync(ct);

    // ---------------------------------------------------------------- game invites

    /// <summary>
    /// Invites friends, or a whole party, to the room you are in. Only friends and fellow party members can be invited, and
    /// they may then join without the room password. Online players get a live invite.
    /// </summary>
    public async Task<int> InviteAsync(Guid me, IReadOnlyCollection<Guid>? userIds, Guid? partyId, CancellationToken ct)
    {
        string? partyName = null;
        var targets = new HashSet<Guid>();
        if (partyId is { } pid)
        {
            var party = await db.Parties.AsNoTracking().Include(p => p.Members).FirstOrDefaultAsync(p => p.Id == pid, ct);
            if (party is null || party.Members.All(m => m.UserId != me)) throw NotFound();
            partyName = party.Name;
            targets.UnionWith(party.Members.Select(m => m.UserId));
        }
        if (userIds is { Count: > 0 })
        {
            var friends = (await FriendIdsAsync(me, ct)).ToHashSet();
            if (userIds.Any(id => !friends.Contains(id))) throw new SocialException("You can only invite your friends.");
            targets.UnionWith(userIds);
        }
        targets.Remove(me);
        if (targets.Count == 0) throw new SocialException("Choose who to invite.");

        var info = rooms.Invite(me, targets) ?? throw new SocialException("Create or join a room first, then invite.", StatusCodes.Status409Conflict);
        var invite = new GameInvite(me, await NameOfAsync(me, ct), info.Code, info.GameType, info.Name, info.Players, info.MaxPlayers, info.Playing, partyName);
        var online = targets.Where(connections.IsOnline).ToList();
        await hub.Clients.Users(online.Select(t => t.ToString()).ToList()).SendAsync("GameInvite", invite, ct);
        return online.Count;
    }

    // ---------------------------------------------------------------- presence

    /// <summary>Tells a player's friends that they came online or went offline (first / last connection only).</summary>
    public async Task PresenceChangedAsync(Guid userId, bool online)
    {
        var friends = await FriendIdsAsync(userId, CancellationToken.None);
        var listening = friends.Where(connections.IsOnline).Select(f => f.ToString()).ToList();
        if (listening.Count > 0) await hub.Clients.Users(listening).SendAsync("FriendsChanged");
    }

    // ---------------------------------------------------------------- helpers

    private Task PushAsync(IEnumerable<Guid> users, string method) =>
        hub.Clients.Users(users.Distinct().Select(u => u.ToString()).ToList()).SendAsync(method);

    private static SocialException NotFound() => new("Party not found.", StatusCodes.Status404NotFound);

    private static string Clean(string? text)
    {
        var clean = RoomService.CleanText(text, MaxMessage);
        if (clean.Length == 0) throw new SocialException("Write a message first.");
        return clean;
    }

    private static string CleanName(string? name)
    {
        var clean = RoomService.CleanText(name, MaxPartyName);
        if (clean.Length < 2) throw new SocialException($"Give the party a name of 2-{MaxPartyName} characters.");
        return clean;
    }

    private async Task<string> NameOfAsync(Guid id, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.DisplayName).FirstOrDefaultAsync(ct) ?? "Someone";

    private Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
    }

    private static PartyMessageView ToView(PartyMessage m, IReadOnlyDictionary<Guid, string> names) =>
        new(m.Id, m.PartyId, m.UserId, m.UserId is { } id ? names.GetValueOrDefault(id, "Deleted player") : null, m.Text, m.SentAt);
}
