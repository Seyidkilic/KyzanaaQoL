# Changelog

## 1.1.0

New:

- **Rejoin.** If you lose the connection, crash or leave, you can come back to the running game with everything you had:
  items, armor, powerups, health and your place on the island. Press the "Rejoin" button in the main menu. The host and
  the player who comes back both need 1.1.0. Only players who were in that game are let in.
- The powerup of a chest goes straight to the player who opened it, nobody has to pick it up from the ground. The host can
  switch that off with `ChestPowerupToPlayer`.
- Everybody now sees the same amounts in the chests of the island. Muck rolled them separately on every PC.

Fixed:

- The choice window of the 3-choice chests never opened for players who joined a host. It does now.
- The choice window stayed open after the time to choose was over, and a pick did nothing then. It closes by itself now.
- Powerup tooltips and the loot magnet stopped working from the second game on without restarting Muck.
- A player whose game crashed stayed on the island as a motionless figure for up to a minute.

Tested over Steam with two accounts, also with added lag and packet loss. Three or more players and players on different
networks are not tested yet; please report what you see on GitHub.

## 1.0.0

First release.

- Opening a Chief chest no longer makes the villagers hostile (host-authoritative).
- Village and boss markers on the world map, and a minimap that the `N` key cycles between small, large and hidden.
- Stacks of up to 250 in your own inventory and hotbar. Chests, furnaces and cauldrons stay at 69.
- Hovering a powerup icon shows its stack count and exact stat bonuses.
- Powerup chests offer 3 choices, and the powerup drops at the opener's feet.
- Mob and boss HP numbers, a night and boss-night timer, and bigger damage numbers.
- A loot magnet with 1.5 m of extra pickup reach.
- Breaking a building piece no longer brings down the pieces above it (host-authoritative).
