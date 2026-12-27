# Arrange machines: plan

**Goal:** the user drags each secondary machine to any of the four sides of the PC, and the mouse crosses there.
**Spec:** docs/superpowers/specs/2026-12-27-arrange-machines-design.md
**Constraints:** no protocol change; old settings files keep their meaning; left and right behave as before.

- [x] **1. Geometry** (`Geometry.cs`, `GeometryTests`, `ScreenTests`): `Side { Left, Right, Top, Bottom }`, `int Past(Side, PointI)` (over 0 is beyond), `double Fraction(Side, PointI)`, `Entry(Side, double)`, `Beside` for four sides. Top and Bottom follow the monitors in that column.
- [x] **2. Settings** (`AppSettings.cs`, `SettingsTests`): `Side? SecondPlace` in the file, `Side SecondSide` (opposite when absent or taken), `Placed(bool second, Side)` swaps when taken; `Without` and `Swapped` keep each machine where it stands.
- [x] **3. Engine** (`SwitchEngine.cs`, `PcInput.cs`, `SwitchEngineTests`, `InputTests`): `SecondSide`, `Clock`; 250 ms push at Top and Bottom, both ways. `PcInput.OnSecond`.
- [x] **4. Map** (`Core/MachineMap.cs`, `MachineMapTests`, `App/Views/MachineMap.xaml(.cs)`, `PcPage`, `PcViewModel`): place blocks in an area, find the side for a point, drag and arrow keys.
- [x] **5. Texts and checks**: README, two-machine checks, full suite, run the app and look at the map.

**Review focus:** a flick to the top to click a tab; sliding along the top edge; monitors of different heights; both machines vertical; both machines meeting at a corner; settings from the old version; moving a machine while the mouse is on it.
