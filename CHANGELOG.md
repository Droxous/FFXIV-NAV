# Changelog

The release takes its text from the section of its version.

## 2.1.0.0

First release of Tireless Navigation, a fork of MappingTheRealm made for the quest plugin Tireless. It has been tested in simulation, but not in the game yet, so watch it for a while before you leave it alone.

- Notices when the character is stuck, walks back and takes a route around that spot.
- Keeps more distance at corners and pillars, and goes through the middle of doors.
- Remembers places where it got stuck and jumps that failed, also after a restart, and avoids them while there is another way.
- Records what happened each time it got stuck, to copy as text under Settings > Navigation > Movement.

Disable MappingTheRealm before you turn this on, since both answer the same calls from other plugins.
