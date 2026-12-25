# B.A.D.

**It's just a fishing station.** *With a bad temper. And teeth... lots of teeth.*

Somebody aboard had nothing to do, and a C.E.D. This is what came out. B.A.D. lives in a cage under your hull, leaves by itself when something swims by, and bites it until it stops moving. Then a sailor can go and harvest what is left.

Version 0.6.3. Made for Torpedia 0.1.6091 and [TorpediaML](https://github.com/NitroEvil/TorpediaML) 0.6.0.

**It needs the C.E.D. mod**, enabled and *above* B.A.D. in the mod list (drag the rows in the game's Mods menu).

## How to use it

1. Make a **B.A.D.** at the Advanced Crafting Bench: 1 C.E.D. Mk I, 4 Steel, 10 Steel Screws, 1 Electronics.
2. Build the **B.A.D. Cage** under the hull, 3 cells wide and 2 high: 10 Steel, 8 Steel Screws, 4 Wire. Bring a cable into one of the three hull blocks above it.
3. Build the **B.A.D. Console** inside and wire it: 2 Steel, 1 Electronics, 2 Wire. It starts switched off.
4. With the console off, have a sailor dock the drone in the cage.
5. **Get everybody out of the water.** Turn the console on.

## What it does

- It wakes up when something moves within 30 m of the cage, and follows it up to 60 m. Hover the cage or the console to see both circles.
- It bites, holds on and keeps biting. It goes for what you marked with Attack first.
- **Your crew counts as food.** You can turn that off in the mod settings.
- **You cannot call it back.** Turning the console off only keeps it from leaving next time.
- It comes home when nothing moves any more, or when the battery runs low. The battery lasts 2 minutes. The cage recharges it in 2 minutes with 5 kW, and draws nothing when it is full.
- Out of battery it stays where it is, until a sailor or the vessel gets close to it.
- Click on it and the camera follows it. Esc lets go.

## A predator, not a weapon

It hunts peaceful and small creatures, and a reef shark at most, which bites back. Anything bigger it ignores, even if you mark it: great whites, hammerheads, orcas, giant squid, giant crabs, the Kraken. If one of them comes close it drops everything and hides in its cage.

**If you like dolphins, don't turn it on while they're around.** They're cute and cuddly. B.A.D. is bad.

Whales are peaceful, so it tries. They have a tail, and they use it.

## Installing

Copy the `BAD` folder into `Documents\My Games\Torpedia\Mods`, start the game with TorpediaML and enable C.E.D. and B.A.D., in that order. Back up your save first.

Before you remove the mod, throw the drone in a trash can and demolish the cage and the console.

## Settings

Both distances, whether it bites your crew, strength of the bite, speed, battery, light, battery lost when it gets hurt, and whether a reef shark it leaves alive takes it out on your vessel.

## Building it yourself

Put the game libraries (`TorpediaML.exe --extract-refs <folder>`), `TorpediaML.Loader.dll` and `0Harmony.dll` in `refs`, then run `dotnet build src/BAD/BAD.csproj -c Release`. `compila.ps1` does all of it on Windows and installs the mod; its messages are in Italian.

## Credits

Design and testing by ajeje, code by Claude (Anthropic's AI). MIT License.
