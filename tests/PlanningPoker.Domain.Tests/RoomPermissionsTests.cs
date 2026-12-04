using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Domain.Tests;

public sealed class RoomPermissionsTests
{
    [Theory]
    [InlineData(ParticipantRole.Facilitator, true)]
    [InlineData(ParticipantRole.Voter, true)]
    [InlineData(ParticipantRole.Observer, false)]
    public void Facilitators_and_voters_may_vote_and_observers_may_not(ParticipantRole role, bool allowed)
    {
        Assert.Equal(allowed, RoomPermissions.CanVote(role));
    }

    [Theory]
    [InlineData(ParticipantRole.Facilitator, true)]
    [InlineData(ParticipantRole.Voter, false)]
    [InlineData(ParticipantRole.Observer, false)]
    public void Only_the_facilitator_may_reveal_revote_clear_votes_change_the_deck_manage_stories_control_the_timer_export_or_close(
        ParticipantRole role, bool allowed)
    {
        Assert.Equal(allowed, RoomPermissions.CanReveal(role));
        Assert.Equal(allowed, RoomPermissions.CanRevote(role));
        Assert.Equal(allowed, RoomPermissions.CanClearVotes(role));
        Assert.Equal(allowed, RoomPermissions.CanChangeDeck(role));
        Assert.Equal(allowed, RoomPermissions.CanManageStories(role));
        Assert.Equal(allowed, RoomPermissions.CanControlTimer(role));
        Assert.Equal(allowed, RoomPermissions.CanExport(role));
        Assert.Equal(allowed, RoomPermissions.CanClose(role));
    }
}
