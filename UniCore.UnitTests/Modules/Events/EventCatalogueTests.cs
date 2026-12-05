using UniCore.Application.Common.Abstractions;
using UniCore.Domain.Common.Events;

namespace UniCore.UnitTests.Modules.Events
{
    // The contract every domain event keeps, so the outbox can deliver it at least once and handlers can deduplicate by EventId.
    public class EventCatalogueTests
    {
        // Events nobody consumes yet. Adding an event without a handler must be a conscious choice: put it here and say why in docs/events.md.
        private static readonly HashSet<string> NoHandlerYet = ["AssessmentClosed", "EmployeeTerminated", "SectionScheduled"];

        private static List<Type> AllEvents() =>
            [.. typeof(IDomainEvent).Assembly.GetTypes().Where(t => typeof(IDomainEvent).IsAssignableFrom(t) && t is { IsInterface: false, IsAbstract: false }).OrderBy(t => t.Name)];

        private static HashSet<Type> HandledEvents() =>
            [.. typeof(IDomainEventHandler<>).Assembly.GetTypes()
                .Where(t => t is { IsInterface: false, IsAbstract: false })
                .SelectMany(t => t.GetInterfaces())
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>))
                .Select(i => i.GetGenericArguments()[0])];

        [Fact]
        public void The_catalogue_is_not_empty()
            => Assert.NotEmpty(AllEvents());

        [Fact]
        public void Every_event_has_an_event_id_and_an_occurrence_time_of_the_expected_types()
        {
            foreach (var type in AllEvents())
            {
                Assert.True(type.GetProperty(nameof(IDomainEvent.EventId))?.PropertyType == typeof(Guid), $"{type.Name}.EventId must be a Guid");
                Assert.True(type.GetProperty(nameof(IDomainEvent.OccurredAt))?.PropertyType == typeof(DateTimeOffset), $"{type.Name}.OccurredAt must be a DateTimeOffset");
            }
        }

        [Fact]
        public void Every_event_is_an_immutable_sealed_record()
        {
            foreach (var type in AllEvents())
            {
                Assert.True(type.IsSealed, $"{type.Name} must be sealed");
                Assert.NotNull(type.GetMethod("<Clone>$"));
                Assert.All(type.GetProperties(), p => Assert.True(p.SetMethod is null || p.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Any(), $"{type.Name}.{p.Name} must be init-only"));
            }
        }

        [Fact]
        public void Event_names_are_unique_because_the_outbox_stores_them_by_name()
        {
            var duplicates = AllEvents().GroupBy(t => t.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();

            Assert.Empty(duplicates);
        }

        [Fact]
        public void Every_event_has_a_handler_unless_it_is_on_the_no_handler_list()
        {
            var handled = HandledEvents();
            var missing = AllEvents().Where(t => !handled.Contains(t) && !NoHandlerYet.Contains(t.Name)).Select(t => t.Name).ToList();

            Assert.Empty(missing);
        }

        [Fact]
        public void The_no_handler_list_has_no_stale_entries()
        {
            var handled = HandledEvents().Select(t => t.Name).ToHashSet();
            var names = AllEvents().Select(t => t.Name).ToHashSet();

            Assert.All(NoHandlerYet, name =>
            {
                Assert.Contains(name, names);
                Assert.DoesNotContain(name, handled);
            });
        }
    }
}
