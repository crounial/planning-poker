using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Domain.Tests;

public sealed class RoomDefaultsTests
{
    [Fact]
    public void New_room_is_open_with_no_facilitator_and_empty_collections()
    {
        var room = new Room();

        Assert.Equal(RoomStatus.Open, room.Status);
        Assert.Null(room.FacilitatorParticipantId);
        Assert.Null(room.CurrentStoryId);
        Assert.Equal(TimerStatus.Idle, room.TimerStatus);
        Assert.Equal(0, room.TimerDurationSeconds);
        Assert.Null(room.TimerEndsAt);
        Assert.Null(room.TimerRemainingSeconds);
        Assert.Null(room.ClosedAt);
        Assert.Empty(room.Participants);
        Assert.Empty(room.Stories);
    }

    [Fact]
    public void New_story_is_pending_in_round_one()
    {
        var story = new Story();

        Assert.Equal(StoryStatus.Pending, story.Status);
        Assert.Equal(1, story.CurrentRound);
        Assert.Null(story.FinalEstimate);
        Assert.Empty(story.Votes);
    }

    [Fact]
    public void New_vote_starts_in_round_one()
    {
        Assert.Equal(1, new Vote().Round);
    }
}
