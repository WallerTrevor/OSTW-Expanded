"""Mutation check for the library's nearest pools (Modules/OSTW library/effects/nearest.ostw: NearestPool, GridPointNear):
breaks one place of the module at a time and runs NearestPoolTest, reporting whether the tests caught it. Nothing is
built: the mutation goes in the copy the test build reads (Deltinteger.Tests/bin/Debug/net8.0/Modules/...), which is
put back after each, and at the end. Build the tests first (dotnet build in Deltinteger.Tests).
Usage: python3 mutate_nearest.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see: the comments, and the names of the working-space fields (Incoming,
Freed), which only name workshop variables."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
TESTS = ROOT / 'Deltinteger.Tests'
SOURCE = ROOT / 'Deltinteger' / 'Modules' / 'OSTW library' / 'effects' / 'nearest.ostw'
BUILT = TESTS / 'bin' / 'Debug' / 'net8.0' / 'Modules' / 'OSTW library' / 'effects' / 'nearest.ostw'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~Deltinteger.Tests.NearestPoolTest.'
TIMEOUT = 300

# (label, old, new), or (label, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Slots without a point.
    ('the parked spot moves', 'Vector NearestPoolParked(): Vector(0, -1000, 0);', 'Vector NearestPoolParked(): Vector(0, -999, 0);'),
    ('the slot at the end reads the array', 'slot < Slots.Length ? Slots[slot]', 'slot <= Slots.Length ? Slots[slot]'),
    ('a slot past the end reads the array', 'public Vector Slot(in Number slot): slot < Slots.Length ? Slots[slot] : NearestPoolParked();',
     'public Vector Slot(in Number slot): Slots[slot];'),
    ('pools start unset', 'public Vector[] Slots = [];', 'public Vector[] Slots;'),

    # When to choose again.
    ('IsOutOfDate: a pool never chosen is up to date', 'meters = 1): Slots.Length == 0 || DistanceBetween(From, spot) >= meters;',
     'meters = 1): DistanceBetween(From, spot) >= meters;'),
    ('IsOutOfDate: exactly the meters is not enough', 'meters = 1): Slots.Length == 0 || DistanceBetween(From, spot) >= meters;',
     'meters = 1): Slots.Length == 0 || DistanceBetween(From, spot) > meters;'),
    ('IsOutOfDate: 2 meters by default', 'public Boolean IsOutOfDate(in Vector spot, in Number meters = 1)', 'public Boolean IsOutOfDate(in Vector spot, in Number meters = 2)'),
    ('IsOutOfDateInView: a pool never chosen is up to date', '        Slots.Length == 0 || DistanceBetween(From, spot) >= meters || AngleBetweenVectors',
     '        DistanceBetween(From, spot) >= meters || AngleBetweenVectors'),
    ("IsOutOfDateInView: moving doesn't count", 'Slots.Length == 0 || DistanceBetween(From, spot) >= meters || AngleBetweenVectors(Facing, facing) >= degrees;',
     'Slots.Length == 0 || AngleBetweenVectors(Facing, facing) >= degrees;'),
    ("IsOutOfDateInView: turning doesn't count", 'Slots.Length == 0 || DistanceBetween(From, spot) >= meters || AngleBetweenVectors(Facing, facing) >= degrees;',
     'Slots.Length == 0 || DistanceBetween(From, spot) >= meters;'),
    ('IsOutOfDateInView: 100 degrees by default', 'in Number meters = 1, in Number degrees = 1):', 'in Number meters = 1, in Number degrees = 100):'),
    ('IsOutOfDateInView: 5 meters by default', 'in Vector facing, in Number meters = 1, in Number degrees = 1):', 'in Vector facing, in Number meters = 5, in Number degrees = 1):'),

    # The orders.
    ('nearest last', 'points.SortedArray(point => DistanceBetween(From, point));', 'points.SortedArray(point => -DistanceBetween(From, point));'),
    ('in view from the point', 'points.SortedArray(point => AngleBetweenVectors(Facing, DirectionTowards(From, point)));',
     'points.SortedArray(point => AngleBetweenVectors(Facing, DirectionTowards(point, From)));'),
    ('in view is out of view', '(AngleBetweenVectors(Facing, DirectionTowards(From, point)) > degrees) * 10000);',
     '(AngleBetweenVectors(Facing, DirectionTowards(From, point)) < degrees) * 10000);'),
    ('out of view counts 1 meter', '(AngleBetweenVectors(Facing, DirectionTowards(From, point)) > degrees) * 10000);',
     '(AngleBetweenVectors(Facing, DirectionTowards(From, point)) > degrees) * 1);'),
    ('nearest in view ignores the view', '''points.SortedArray(point => DistanceBetween(From, point) +
        (AngleBetweenVectors(Facing, DirectionTowards(From, point)) > degrees) * 10000);''', '''points.SortedArray(point => DistanceBetween(From, point));'''),

    # The Choose... and Sort... methods.
    ("ChooseNearest doesn't set From", '''    public ref void ChooseNearest(in Vector[] points, in Number size, in Vector spot)
    {
        From = spot;
''', '''    public ref void ChooseNearest(in Vector[] points, in Number size, in Vector spot)
    {
'''),
    ('ChooseNearest chooses one more', 'Choose(NearestFirst(points).Slice(0, size));', 'Choose(NearestFirst(points).Slice(0, size + 1));'),
    ("ChooseInView doesn't set From", '''    public ref void ChooseInView(in Vector[] points, in Number size, in Vector spot, in Vector facing)
    {
        From = spot;
''', '''    public ref void ChooseInView(in Vector[] points, in Number size, in Vector spot, in Vector facing)
    {
'''),
    ("ChooseInView doesn't set Facing", '''        Facing = facing;
        Choose(InViewFirst(points).Slice(0, size));''', '''        Choose(InViewFirst(points).Slice(0, size));'''),
    ('ChooseInView chooses nearest', 'Choose(InViewFirst(points).Slice(0, size));', 'Choose(NearestFirst(points).Slice(0, size));'),
    ("ChooseNearestInView doesn't set From", '''    public ref void ChooseNearestInView(in Vector[] points, in Number size, in Vector spot, in Vector facing, in Number degrees = 60)
    {
        From = spot;
''', '''    public ref void ChooseNearestInView(in Vector[] points, in Number size, in Vector spot, in Vector facing, in Number degrees = 60)
    {
'''),
    ("ChooseNearestInView doesn't set Facing", '''        Facing = facing;
        Choose(NearestInViewFirst(points, degrees).Slice(0, size));''', '''        Choose(NearestInViewFirst(points, degrees).Slice(0, size));'''),
    ('ChooseNearestInView: 30 degrees by default',
     'public ref void ChooseNearestInView(in Vector[] points, in Number size, in Vector spot, in Vector facing, in Number degrees = 60)',
     'public ref void ChooseNearestInView(in Vector[] points, in Number size, in Vector spot, in Vector facing, in Number degrees = 30)'),
    ("SortNearest doesn't set From", '''    public ref void SortNearest(in Vector[] points, in Number size, in Vector spot)
    {
        From = spot;
''', '''    public ref void SortNearest(in Vector[] points, in Number size, in Vector spot)
    {
'''),
    ('SortNearest keeps the slots', 'Slots = NearestFirst(points).Slice(0, size);', 'Choose(NearestFirst(points).Slice(0, size));'),
    ("SortInView doesn't set From", '''    public ref void SortInView(in Vector[] points, in Number size, in Vector spot, in Vector facing)
    {
        From = spot;
''', '''    public ref void SortInView(in Vector[] points, in Number size, in Vector spot, in Vector facing)
    {
'''),
    ("SortInView doesn't set Facing", '''        Facing = facing;
        Slots = InViewFirst(points).Slice(0, size);''', '''        Slots = InViewFirst(points).Slice(0, size);'''),
    ("SortNearestInView doesn't set From", '''    public ref void SortNearestInView(in Vector[] points, in Number size, in Vector spot, in Vector facing, in Number degrees = 60)
    {
        From = spot;
''', '''    public ref void SortNearestInView(in Vector[] points, in Number size, in Vector spot, in Vector facing, in Number degrees = 60)
    {
'''),
    ("SortNearestInView doesn't set Facing", '''        Facing = facing;
        Slots = NearestInViewFirst(points, degrees).Slice(0, size);''', '''        Slots = NearestInViewFirst(points, degrees).Slice(0, size);'''),
    ('SortNearestInView: 30 degrees by default',
     'public ref void SortNearestInView(in Vector[] points, in Number size, in Vector spot, in Vector facing, in Number degrees = 60)',
     'public ref void SortNearestInView(in Vector[] points, in Number size, in Vector spot, in Vector facing, in Number degrees = 30)'),

    # Choose: keeping slots.
    ('no slot is kept', 'Slots = Slots.Map(slot => Incoming.Contains(slot) ? slot : NearestPoolParked());', 'Slots = Slots.Map(slot => NearestPoolParked());'),
    ('no slot is freed', '        Slots = Slots.Map(slot => Incoming.Contains(slot) ? slot : NearestPoolParked());\n', ''),
    ('kept points come in again', 'Incoming.FilteredArray(point => !Slots.Contains(point))', 'Incoming'),
    ('only kept points come in', 'Incoming.FilteredArray(point => !Slots.Contains(point))', 'Incoming.FilteredArray(point => Slots.Contains(point))'),
    ('no parked spot first', [('Incoming = [NearestPoolParked()].Append(Incoming.FilteredArray(point => !Slots.Contains(point)));',
                                'Incoming = Incoming.FilteredArray(point => !Slots.Contains(point));'),
                               ('.Slice(0, Incoming.Length - 1);', '.Slice(0, Incoming.Length);'),
                               ('Incoming[1 + Freed.IndexOf(place)]', 'Incoming[Freed.IndexOf(place)]'),
                               ('Incoming.Slice(1 + Freed.Length, Incoming.Length)', 'Incoming.Slice(Freed.Length, Incoming.Length)')]),
    ('every freed slot gets a point', '.FilteredArray(place => Slots[place] == NearestPoolParked()).Slice(0, Incoming.Length - 1);',
     '.FilteredArray(place => Slots[place] == NearestPoolParked());'),
    ('freed slots get one point too many', '.Slice(0, Incoming.Length - 1);', '.Slice(0, Incoming.Length);'),
    ('the kept slots are the freed ones', 'FilteredArray(place => Slots[place] == NearestPoolParked())', 'FilteredArray(place => Slots[place] != NearestPoolParked())'),
    ('kept slots take new points', 'slot == NearestPoolParked() ? Incoming[1 + Freed.IndexOf(place)] : slot', 'slot != NearestPoolParked() ? Incoming[1 + Freed.IndexOf(place)] : slot'),
    ('a freed slot takes the next rank', 'Incoming[1 + Freed.IndexOf(place)]', 'Incoming[2 + Freed.IndexOf(place)]'),
    ('more points are not added', '''            .Append(Incoming.Slice(1 + Freed.Length, Incoming.Length));''', ''';'''),
    ('the last given is added again', 'Incoming.Slice(1 + Freed.Length, Incoming.Length)', 'Incoming.Slice(Freed.Length, Incoming.Length)'),

    # Show.
    ('Show: one wait every 15', 'if (loop % 16 == 15)', 'if (loop % 15 == 14)'),
    ('Show: a wait after the first', 'if (loop % 16 == 15)', 'if (loop % 16 == 0)'),
    ("Show: the slot isn't fixed", 'Slot(EvaluateOnce(loop))', 'Slot(loop)'),
    ("Show: the position isn't updated", 'EffectRev.VisibleToPositionAndRadius);\n            if', 'EffectRev.VisibleToAndRadius);\n            if'),
    ('Show: spheres by default', 'Effect type = Effect.Orb', 'Effect type = Effect.Sphere'),
    ('Show: 1 meter by default', 'in Number radius = 0.5,', 'in Number radius = 1,'),
    ('Show: one effect too many', 'for (loop = 0; size; 1)', 'for (loop = 0; size + 1; 1)'),

    # Grids.
    ('the nearest point is rounded down', 'RoundToInteger(offset / spacing, Rounding.Nearest)', 'RoundToInteger(offset / spacing, Rounding.Down)'),
    ('half the box rounds up', 'RoundToInteger(box / 2, Rounding.Down)', 'RoundToInteger(box / 2, Rounding.Up)'),
    ('the box can start before the line', 'Min(Max(RoundToInteger(offset / spacing, Rounding.Nearest) - RoundToInteger(box / 2, Rounding.Down), 0), count - box)',
     'Min(RoundToInteger(offset / spacing, Rounding.Nearest) - RoundToInteger(box / 2, Rounding.Down), count - box)'),
    ('the box can go past the line', 'Min(Max(RoundToInteger(offset / spacing, Rounding.Nearest) - RoundToInteger(box / 2, Rounding.Down), 0), count - box)',
     'Max(RoundToInteger(offset / spacing, Rounding.Nearest) - RoundToInteger(box / 2, Rounding.Down), 0)'),
    ('a place keeps its point below the box', '- place) / box, Rounding.Up);', '- place) / box, Rounding.Down);'),
    ('a place is its point', 'Number GridPlaceNear(in Number offset, in Number place, in Number spacing, in Number count, in Number box): place + box * RoundToInteger(',
     'Number GridPlaceNear(in Number offset, in Number place, in Number spacing, in Number count, in Number box): place + 0 * RoundToInteger('),
    ('grid points from the origin', '''in Number layers, in Number across, in Number high): corner + spacing * Vector(''',
     '''in Number layers, in Number across, in Number high): spacing * Vector('''),
    ('grid points 1 meter apart', '''in Number layers, in Number across, in Number high): corner + spacing * Vector(''',
     '''in Number layers, in Number across, in Number high): corner + Vector('''),
    ("the grid's X is the viewer's", '        GridPlaceNear(XOf(viewer) - XOf(corner), slot, spacing, columns, across),\n        GridPlaceNear(YOf',
     '        GridPlaceNear(XOf(viewer), slot, spacing, columns, across),\n        GridPlaceNear(YOf'),
    ('columns go one by one', '        GridPlaceNear(XOf(viewer) - XOf(corner), slot, spacing, columns, across),\n        GridPlaceNear(YOf',
     '        GridPlaceNear(XOf(viewer) - XOf(corner), RoundToInteger(slot / across, Rounding.Down), spacing, columns, across),\n        GridPlaceNear(YOf'),
    ('layers count by across', 'RoundToInteger(slot / (across * across), Rounding.Down)', 'RoundToInteger(slot / across, Rounding.Down)'),
    ('layers are rows', 'spacing, layers, high),', 'spacing, rows, high),'),
    ('layers are across tall', 'spacing, layers, high),', 'spacing, layers, across),'),
    ('rows count by across', 'spacing, layers, high),\n        GridPlaceNear(ZOf(viewer) - ZOf(corner), RoundToInteger(slot / across, Rounding.Down),',
     'spacing, layers, high),\n        GridPlaceNear(ZOf(viewer) - ZOf(corner), slot,'),
    ('flat grids are a meter up', '''        GridPlaceNear(XOf(viewer) - XOf(corner), slot, spacing, columns, across),
        0,''', '''        GridPlaceNear(XOf(viewer) - XOf(corner), slot, spacing, columns, across),
        1,'''),
    ('flat grids start at the origin', '''    in Number across): corner + spacing * Vector(''', '''    in Number across): spacing * Vector('''),
    ("flat grids' rows are columns", '        0,\n        GridPlaceNear(ZOf(viewer) - ZOf(corner), RoundToInteger(slot / across, Rounding.Down), spacing, rows, across));',
     '        0,\n        GridPlaceNear(ZOf(viewer) - ZOf(corner), RoundToInteger(slot / across, Rounding.Down), spacing, columns, across));'),
]


def run(command, cwd, timeout=None):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True, timeout=timeout)


def places(number):
    entry = MUTATIONS[number - 1]
    return entry[1] if len(entry) == 2 else [(entry[1], entry[2])]


def mutated(number, text):
    """The text with the mutation made (None when a place is not there once), and the counts of each place."""
    counts = []
    for old, new in places(number):
        counts.append(text.count(old))
        text = text.replace(old, new)
    return (text if all(count == 1 for count in counts) else None), counts


def main():
    args = [arg for arg in sys.argv[1:] if arg != '--check']
    chosen = [int(arg) for arg in args] or range(1, len(MUTATIONS) + 1)
    original = BUILT.read_bytes()
    if original != SOURCE.read_bytes():
        sys.exit(f'{BUILT} is not the same as {SOURCE}: build the tests first.')
    text = original.decode()
    if '--check' in sys.argv:
        for number in chosen:
            counts = mutated(number, text)[1]
            if any(count != 1 for count in counts):
                print(f'{number:2} {MUTATIONS[number - 1][0]}: the place is there {counts} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    try:
        for number in chosen:
            label = MUTATIONS[number - 1][0]
            changed, counts = mutated(number, text)
            if changed is None:
                print(f'{number:2} {label}: the place is not there once ({counts})', flush=True)
                survived.append(number)
                continue
            BUILT.write_bytes(changed.encode())
            try:
                test = run(['dotnet', 'test', '--no-build', '--filter', FILTER], TESTS, timeout=TIMEOUT)
            except subprocess.TimeoutExpired:
                print(f'{number:2} {label}: KILLED (the tests hang)', flush=True)
                continue
            finally:
                BUILT.write_bytes(original)
            failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith('Failed ')]
            if test.returncode != 0:
                print(f'{number:2} {label}: KILLED by {len(failed)}: {"; ".join(failed)[:300]}', flush=True)
            else:
                print(f'{number:2} {label}: SURVIVED', flush=True)
                survived.append(number)
    finally:
        BUILT.write_bytes(original)
    print('survived:', survived or 'none', flush=True)


if __name__ == '__main__':
    main()
