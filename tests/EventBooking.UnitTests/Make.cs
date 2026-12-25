using EventBooking.Core.Events;

namespace EventBooking.UnitTests;

internal static class Make
{
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public static Guid Id(int number) => new($"00000000-0000-0000-0000-{number:D12}");

    public static EventSummary Event(
        int id = 1,
        DateTimeOffset? startsAt = null,
        string title = "Quiz night",
        string? posterTitle = null,
        Category category = Category.Music,
        int capacity = 10,
        int booked = 0) =>
        new(Id(id), title, posterTitle ?? title, category, startsAt ?? Now.AddDays(1), "Room 2", capacity, booked);

    public static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "EventBooking.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("EventBooking.slnx not found above the tests.");
    }
}
