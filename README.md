# Kombi Shift 2 - Group 6

**Team learning starts at [Docs/Assessment/START_HERE.md](Docs/Assessment/START_HERE.md).**

The current assessed project is this folder. Use Unity **6000.6.2f1** and open `Assets/KombiShift2/Scenes/KombiMainMenu.unity`, or choose **Kombi Shift > Play Main Menu**.

Choose **Trip Market**, pick a route from where your kombi is parked, then choose **Start Trip**. The CBD rank sits downtown and nine suburbs keep their real bearings and relative distances from Africa Unity Square (OpenStreetMap), scaled to the preserved city. Routes are hub-and-spoke across 23 suburbs: CBD to suburb, suburb back to the CBD, a hop to a neighbouring suburb (for example Glen View is reached from the CBD, from Highfield or from Glen Norah), or a through-route such as CBD → Glen View via Highfield. Distances and fares are real Harare values (about US$1–2, more at peak).

**Daily Target career:** each day you owe the kombi owner US$50 and pay for diesel from your takings; the rest is your pay. A day runs 05:30–20:00 and the clock decides peak or off-peak and which way commuters flow. Five named AI crews work the same routes; the two on your road race you for your next queue, and the weekly **Standings** rank everyone by take-home. Each route keeps a local top-10 of your best runs. **End Day** hands over to the owner. Direct driving-scene entry without a selection retains the older seven-stop scenario.

WASD/arrows drive, Space parking brake, S holds to reverse, RMB orbit, wheel zoom, C camera, L lights, V wipers, Q left indicator, E right indicator, X cancel indicators, B look back, Z hazards, H horn, F rear-view mirror, Backspace reset onto the road (−10 s), U HUD detail, Enter end a trip early at the terminal, Escape pause, R restart (from the pause or result screen). Stop below 2 km/h at the active stop and hold Space; boarding is automatic. Deliver passengers at their requested stops and the selected terminal. Fares are credited after alighting; the HUD separates earnings, fines and repairs. T repairs at stops.

**Gamepad:** RT throttle, LT brake/reverse, left stick steer, A handbrake/board, B look back, X repair, Y end trip / restart, View camera, Menu pause, LB/RB indicators, d-pad up lights, right wipers, left cancel indicators, down reset, right stick look, left-stick click horn, right-stick click HUD detail. Menus: d-pad, A select, B back; in the Trip Market Y shows standings and X twice ends the day.

An on-screen control panel (right side) offers indicators, hazards, lights, wipers, horn, mirror, reset and repair by mouse or touch, and a rear-view mirror runs across the top of the screen.

Settings cover master and music volume, sensitivity, chase distance, HUD size (scales up on 1440p/4K), quality, fullscreen and VSync. Passenger happiness builds a reputation that grows or shrinks your queues; destinations vary per rider.

Start with `Docs/Assessment/LEARN_AND_DEFEND.md` for explanations and live-change practice, `Docs/Assessment/CURRENT_DESIGN.md` for the current GDD/report, and `Docs/PROJECT_GUIDE.md` for file navigation. `Docs/Validation/Assessment` contains new staged integration and traffic-query measurements. Historical validation remains separately labelled.

`../../Submission2026` contains current report, slides, tester worksheets and release preparation. The earlier workspace `Submission`, `UnityStarter` and `UnityHDRP` are different versions; their feature claims do not describe this game.

Human playtesting, feedback-based fixes/retests, actual contributions, assigned-book reading, target-machine checks and dependency source hand-in permissions require real evidence. See `Docs/Assessment/AI_AND_ASSET_DECLARATION.md`. No such evidence is invented.

## 9 November service and route expansion

The current source extends the existing roads to approximately 1.25 km/seven stops, adds physical rival driving and utility decisions, individual trip destinations, requests, intermediate alighting, happiness/XP, traffic fines, vehicle condition and T repairs at stops. Fares pay on completed delivery: $2 Morning, $3 Rush. See `Docs/Assessment/EXPANSION_ENGINEERING_REPORT.md` and `EXPANSION_TEST_PLAN.md` for validation scope and remaining gaps. Stage settings are editable under `Assets/Resources`. Existing submission snapshots and prior builds describe the earlier release; new exports use `Builds/Expansion2026` in the parent workspace.

## 11 November existing-city infrastructure

Current implementation and executed evidence: [engineering report](Docs/Assessment/CityInfrastructure/ENGINEERING_REPORT.md). Linux and WebGL builds succeeded; scene, menu and physics fixtures passed 102 checks. Native controls passed. WebGL menu loading was observed; browser driving and human tester records remain pending.

Local Linux build: run `bash Tools/run_city_linux.sh` from this repository. Builds are workspace artifacts under `../../Builds/CityInfrastructure2026`, not committed binaries. For source playback, open the main menu in Unity.

Turn indicators use the kombi's existing RCC lamps: **Q** toggles left, **E** toggles right, and **X** cancels. Pressing the active direction again turns it off; selecting the other direction switches sides. Controls are ignored while paused and indicators clear when the shift ends or the controller is disabled.
