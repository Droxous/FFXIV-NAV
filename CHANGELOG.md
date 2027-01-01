# Changelog

The release takes its text from the section of its version.

## 2.13.0.0

The parts were tested in simulation where that is possible, but not in the game yet, so stay nearby at first.

- Dungeons: A walk no longer gives up while the jumps of the map are still being calculated. It waits up to 3 minutes and goes on as soon as there is a way.
- Dungeons: When only a small gap in the map is in the way, and the ground goes on below it, the character walks or jumps over it. Before, the walk ended with "No local path reaches the target".
- Dungeons: A gate that was left out after a long wait only counts as closed for good once the character was stopped there twice.
- Maps: Jumps over wide gaps are no longer lost when something opens or closes.
- Maps: Zones without arrival positions keep their finished jumps for the next visit, also when you leave before the map is done.
- Routes: When the time for a search runs out, the best route found until then is used instead of none.
- Travel: A trip waits for the map of the ground before it decides that an exit can't be reached, and waiting for it no longer counts as standing still.
- Travel: Leaving a zone by teleport before its map is ready works now.
- Other plugins: They are told when the character waits for Sprint, so they don't take it for being stuck.

## 2.12.2.2

Not tested in the game yet.

- Errors: When two parts of the ground aren't connected, the message has the place where the way ends and where it goes on. That shows what is wrong with the map.

## 2.12.2.1

Not tested in the game yet.

- Display: Maps of other zones that only wait for their turn no longer show "Build queued" on the screen. It looked as if the character was waiting for them.

## 2.12.2.0

The parts were tested in simulation where that is possible, but not in the game yet, so stay nearby at first.

- Movement: A cutscene or a talk in the middle of a walk no longer counts as being stuck. The walk goes on afterwards, and looks for a new way when the scene left the character somewhere else.
- Flying: Waits while the character is still getting on the mount.
- Travel: A step that goes wrong ends the trip with an error. Before, the trip could hang and hold up every plugin until someone stopped it.
- Travel: Starts again by itself when loading the travel data failed. Before, other plugins waited until a reload.
- Maps: In a place without any ground, a search for a way ends after a few seconds instead of waiting without end.
- Maps: Building maps ahead no longer stands still in a zone whose own map isn't saved yet.
- Other plugins: They see that a map is on its way from the start.

## 2.12.1.0

The parts were tested in simulation where that is possible, but not in the game yet, so stay nearby at first.

- Maps: When calculating the jumps of a zone is cut short, for example because you leave the zone, it goes on from there the next time. Before, it started from nothing, so a large zone could stay unfinished for hours. This is kept until the game closes.
- Maps: Balanced uses half the logical processors for the jumps of the zone you are in. A quarter is only for zones you are not in.
- Maps: Jumps count as ready when a map could not be saved or a small part of it failed. Before, other plugins had them calculated again and again.
- Other plugins: They see how far the jumps are instead of 0%.

## 2.12.0.0

This takes over everything new in MappingTheRealm 2.0.0.6 and what came right after it. The parts were tested in simulation where that is possible, but not in the game yet, so stay nearby at first.

- Movement: Jumps are more accurate, ledges are lined up better, and it recovers when a jump falls short.
- Movement: Under water, the character no longer comes up without a reason.
- Flying: Better landing spots, also next to targets that stand higher or in the water.
- Travel: Fewer teleports that aren't needed, no warping back and forth, and fewer detours.
- Travel: Uses the actions that bring you back in places such as the Island Sanctuary, and handles ferries and airships in every language.
- Travel: `/tln interactable <base ID>` goes to the nearest person or object with that ID.
- Maps: Keeps the ground out of places nobody can get to, and reuses more of a map when you come back to a zone or duty.
- Maps: Choose how fast maps are built: Quiet, Balanced, Fast or your own number of cores.
- Other plugins: They can ask for the closest ground near a spot, for a walking way and for a grid of the ground around a place.

## 2.11.0.0

The parts were tested in simulation where that is possible, but not in the game yet, so stay nearby at first.

- Travel: Looking for the closest of many destinations, for example a mender, takes at most a minute. One that is hard to check no longer holds up the others.
- Travel: It also teleports away before a slow map is ready when the goal is in the other half of a city, and for trips to an area, to an NPC by its ID or to any of several NPCs.
- Duties: When the character runs into a gate that really is closed, it plans again instead of ending the move.
- Duties: Closed gates are only left out when the map has ground at both ends of the way.
- Movement: Notices after 8 seconds that it is stuck during a fight too. Before, it could run against a wall until the fight was over.
- Movement: Following somebody goes on when no way leads to them for a moment, instead of ending at once.
- Movement: Whether a place can be reached is no longer answered with no while the character is flying.

## 2.10.0.0

The parts were tested in simulation where that is possible, but not in the game yet, so stay nearby at first.

- Travel: When the map of a zone takes long to build and the trip leads to another zone, the character teleports there after about 8 seconds instead of waiting for the map. It still waits when the map will be ready soon, or when no teleport leads right into that zone.
- Travel: While teleports are blocked, for example in a duty, planning no longer waits half a second every time to make sure.
- Duties: When nothing in the duty is closed, a move without a way ends after 1.5 seconds instead of 4 to 12.
- Failures: A plugin that asks why its trip failed no longer gets the reason of an older trip.

## 2.9.2.0

The parts were tested in simulation, but not in the game yet, so stay nearby at first.

- Duties: When no gate opens for a while, the character no longer stays where it is. It plans as if everything that can open were open, and sets out. This is for duties such as the Stone Vigil, where the game reported many closed gates and no route was found from the entrance.
- Duties: When it runs into a gate that really is closed, that gate counts as closed again. The place is not remembered as one to avoid.
- Duties: Once the duty has begun and there is no gate to walk up to, it waits 4 seconds instead of 12.
- Failures: The message also says how many other closed things are on the map, and how many gates were left out.

## 2.9.1.0

The parts were tested in simulation, but not in the game yet, so stay nearby at first.

- Duties: When another plugin, such as Tireless Duty, asks for a way and a closed gate is in between, the character walks up to the gate, waits until it opens and goes on. Before, that move failed at once. It gives up after 12 seconds in which nothing opens. Fights do not count.
- Failures: When no way is found, the message says why: no known ground at the start or at the target, something in the way, or closed gates and where the nearest one is.
- Route report: No longer says that there is no ground map while the map can already be walked on.

## 2.9.0.0

These were tested in simulation or not at all, but not in the game yet, so stay nearby at first.

- Getting unstuck: When a whole trip gets nowhere for three minutes, it teleports to the nearest aetheryte that helps and starts over, at most twice for one destination. This costs the usual gil. It does not happen when teleports are turned off for the trip.
- Getting unstuck: It feels its way along an obstacle that the map does not know, and remembers its outline, so the next route goes around all of it at once.
- Getting unstuck: Places that problem reports showed to be bad come with the plugin. Once your character gets through one of them, it is forgotten for good.
- Flying: Landing places are searched several at a time, and closed areas that no flight can get into are recognised and remembered, so it stops searching there early.
- Flying: Mounting, flying past a place and landing are now decided in code with its own tests.
- Summary: A new page shows the last 12 hours, 24 hours or 7 days: trips, times stuck, time lost, the worst places and the trips that failed and why. It can be copied as text.
- Planning: When planning takes a moment, the window and the status bar say what it is doing.
- Problem report: Has the shape of the ground around the three worst places, so they can be rebuilt in tests. It still has no names in it.
- Saving: What is still waiting to be saved is written when the plugin closes.

## 2.8.0.0

These were tested in simulation or not at all, but not in the game yet, so stay nearby at first.

- Planning: Every search and every trip now has a time limit: 10 seconds for a search in the air, 15 for one on the ground, 90 for a whole trip and 40 for a trip that starts in the air. Waiting for the map of a zone to be built does not count. At the limit the trip ends and says where the time went.
- Planning: When a trip starts in the air and no flight gets to the target, such as an NPC in a building, it lands on the way and walks in. If it finds no route at all, it lands and plans again from the ground.
- Problem report: Planning that takes longer than 15 seconds is recorded with the zone, the start, the goal, which part was running and for how long.
- Getting unstuck: After three failures in one place, also over several moves, it leaves in another way. Where it can fly, it mounts, flies past the place and lands behind it. Otherwise it walks away in another direction each time, with a jump when nothing is free.
- Getting unstuck: A place is now remembered even when the character cannot walk back from it, and the report says why it could not.
- Getting unstuck: When the way back is short, it goes on over free ground from the second time on, so the new route has room to pass farther away.

## 2.7.0.0

Not tested in the game yet. How the character moves is the same as before.

- Commands: `/tln` replaces `/mtr`, for example `/tln stop` or `/tln flag`. `/tirelessnavigation` does the same. `/mtr` and `/mappingtherealm` are gone, so change macros that use them.
- Names: Menus and the server info bar say TLN, and messages say Tireless Navigation, instead of MTR.
- Settings: A new installation starts with its own settings and no longer copies those of MappingTheRealm. Your settings and saved addresses in Tireless Navigation stay as they are.
- For other plugins: The `MappingTheRealm.*` calls are unchanged. Tireless needs version 17.23.0.0 or newer to find the new command.

## 2.6.0.0

A new look. How the character moves is the same as in 2.5.0.0. It was checked in pictures, but not in the game yet.

- Window: Every page is in one list on the left, one click away. Its sections fold up, and the list can shrink to icons.
- Window: The top shows your route as a line with its stops, where you are on it and the destination, with arrival, cost, the state of the zone's map and a Stop button on every page.
- Status bar: Shows the same line with every stop. Folded up, it is a small ring that fills on the way.
- Theme: A new theme, "Tireless", with its own colours, font and logo. If you had Punish or Knight, it switches to the new one once. Dalamud, Pride and your own colours stay, and all the others can still be chosen.
- Setup, the search bar, the fishing map, the map legend and the messages about failed trips have the new look too.
- The plugin has its own icon.

## 2.5.0.0

These were tested in simulation, but not in the game yet, so stay nearby at first.

- Jumps: Lands farther behind the edge where the floor allows it, and uses Sprint when the jump would only just get there without it. It waits for Sprint when that makes the jump safer. Jumps that only the edge can catch are the last choice.
- Jumps: When the last jump comes down too far from the target, it walks on or reports it, instead of stopping there as if it had arrived.
- Getting unstuck: When something that the map does not know stands right in front of the target, it comes from another side.
- For other plugins: `MappingTheRealm.CanReach` now looks for a real way when the place is in the current zone, so floor that is cut off is no longer reachable. For other zones the answer is the same as before.
- For other plugins: `MappingTheRealm.GetFloor` gives the height at which the character really stands. At steps, curbs and rocks it was up to about a yalm off.
- For other plugins: `MappingTheRealm.BuildZone` answers right away when the map of the zone is already complete, also after a restart.

## 2.4.0.0

These were tested in simulation, but not in the game yet, so stay nearby at first. The first visit to each zone takes longer once, because its map is built again.

- Jumps: Prefers jumps that still work when the character starts a little early, late or beside the takeoff, and presses at the frame closest to the takeoff.
- Jumps: Measures how fast the character really runs. With an effect that makes it faster, jumps and deep drops are planned for that speed.
- Drops: Turns Sprint off before deep drops too, not only before jumps.
- Jumps: Notices after about a second when something is in the way of a run-up, instead of after ten. Waiting for a cast or another plugin does not count.
- Flying and diving: Remembers every place where it touched an obstacle that the map does not know, works out how it is turned, and goes around its nearer end. It also notices sooner when it touches it again.
- Map: Finds narrow doors on the border of two map tiles that are not in line with the grid.
- Source: A workflow looks for new changes in the original MappingTheRealm every week and lists them in an issue.

## 2.3.0.1

Fixes from a problem report. They were tested in simulation, but not in the game yet.

- Jumps: Turns Sprint off before a jump that was planned without it, because it would go too far. If Sprint stays on, it waits at the takeoff until it runs out.
- Jumps: A firm landing a little beside the landing point no longer counts as a failed jump. It walks on from there instead of jumping again.
- Problem report: Trips to different goals from the same place get their own records.

## 2.3.0.0

These were tested in simulation, but not in the game yet, so stay nearby at first.

- Test drive: Sends the character to random places in the zone on foot, with jumps, riding and flying, and writes a report about what went wrong, compared with the last one there. It never teleports, pays or leaves the zone, and ends when you move. Start it under Settings > Navigation > Movement or with `/mtr testdrive`.
- Enemies: Learns which ones attack on their own and walks or rides around them while the detour is short. Turn it off with "Keep away from enemies".
- Trips: Measures how long teleports, the aethernet, zone changes and mounting really take on your computer, and chooses the fastest way with that.
- Jumps: Prefers jumps that worked before over ones that it has never tried.

## 2.2.1.0

- For other plugins: The new call `MappingTheRealm.GetProblemReport` gives the report of the places where the character got stuck, so that Tireless can put it into its own report.

## 2.2.0.0

Fixes found in a review of the whole plugin. They were tested in simulation, but not in the game yet, so stay nearby at first. The first visit to each zone takes longer once, because its map is built again.

- Walking: No longer walks off an edge to a goal beside the walkable area, gets free when it is stuck right at the start, and goes around wide obstacles that the map does not know.
- Walking: Drops of more than 20 yalms are only used when there is no other way, and it turns back when the game hung just before the goal.
- Flying and diving: Goes back and takes another way when it is stuck, no longer circles around points at high speed, and takes off at once toward lower goals.
- Trips: Mounts again after a fight, leaves out a teleport that failed, and goes on when a cutscene plays on arrival. Logging out ends the trip.
- Maps: Loads or builds a map again when that failed or hangs. When a gate, bridge or lift moved, that part is built again, and routes go around it until then.
- Maps: Rooms at the border of two map tiles are complete, and large pillars are round.
- Every wait and every retry has a limit now, and a route that ends early says why.
- A damaged settings file no longer causes trouble, and other plugins can still call this one after the original MappingTheRealm is turned off.
- For other plugins: The new call `MappingTheRealm.GetRouteOwner` says whose route is running.

## 2.1.0.0

First release of Tireless Navigation, a fork of MappingTheRealm made for the quest plugin Tireless. It has been tested in simulation, but not in the game yet, so watch it for a while before you leave it alone.

- Notices when the character is stuck, walks back and takes a route around that spot.
- Keeps more distance at corners and pillars, and goes through the middle of doors.
- Remembers places where it got stuck and jumps that failed, also after a restart, and avoids them while there is another way.
- Records what happened each time it got stuck, to copy as text under Settings > Navigation > Movement.

Disable MappingTheRealm before you turn this on, since both answer the same calls from other plugins.
