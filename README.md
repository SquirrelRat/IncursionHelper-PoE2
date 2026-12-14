# IncursionHelper-PoE2

A dedicated helper plugin for **ExileCore2** to enhance your Incursion Temple experience in Path of Exile 2. It assists with both the **Temple Planning** phase and the active **Incursion Altar** encounters.

---

## Features

### 1. Temple Planning
When using the Temple Console to build your temple (before activation), the plugin helps you choose the best room cards. It reads the cards and displays the corresponding Room Name or Reward directly on the UI.

<img width="808" alt="Altar Progress Lines" src="https://github.com/user-attachments/assets/ebc58e9b-0af5-4da5-b9ee-1d3b8f4b5945" />

<img width="900" alt="Temple console with the reward of each room card and the tiles it upgrades" src="screenshots/temple-console-cards.png" />

---

### 2. Incursion Altar Progress
During the Incursion encounter, the plugin visualizes the Altar activation progress:
*   **Connection Lines:** Red and Green lines connect pedestals to show the activation sequence and progress.
*   **Progress Counter:** Displays a clear text counter (e.g., "Incursion: 2/6") near the Altar to track how many pedestals have been activated.
*   **Pedestal Status:** Highlights individual pedestals to show if they are **Queued** (Next) or **Activated**.

<p float="left">
  <img src="https://github.com/user-attachments/assets/555f2314-4ea3-4450-80fd-937110e2d709" width="45%" />
  <img src="https://github.com/user-attachments/assets/e0d7ae46-058a-427e-976d-684cedb8225e" width="45%" />
</p>

<img width="589" alt="Altar encounter: numbered pedestals, the NEXT marker and the Incursion counter at 1/6" src="screenshots/altar-progress.png" />

---

### 3. Reward & Item Highlights
*   **Reward Benches:** Identifies and labels in-world benches (like the Corruption Altar or Gemcutter) so you don't miss them.
*   **Medallions:** Highlights specific ground items like Medallions to ensure they aren't lost in the clutter.

<img width="213" alt="Item Highlight" src="https://github.com/user-attachments/assets/16fb6627-40d6-4b49-9447-e6768c1540f1" />

---


### 4. Upgrade Suggestions
Upgrade helper to show you where cards and tiles match to upgrade different tiles on the board.
  
<img width="987" height="384" alt="image" src="https://github.com/user-attachments/assets/6c07544a-0e63-406f-a41b-153c4c330076" />

<img width="488" alt="Tile markers on the temple board: green crosses for open upgrade slots, labels naming each upgrade" src="screenshots/temple-tile-highlights.png" />

---

## Installation

1.  Download the plugin source.
2.  Place the `IncursionHelper-PoE2` folder into your `ExileCore2/Plugins/Source/` directory.
3.  Start (or restart) **ExileCore2**.
4.  Enable the plugin in the settings menu (**F12**).

## Configuration

Open the menu with **F12** and pick IncursionHelper. The page has four tabs on the left, with the plugin name and version above them.

General holds the master switch, the encounter phase suffix on the Incursion counter, and auto-hide on hover. Pedestals covers the discs: whether the rings show, their radius and thickness, the order numbers and their size, the link lines, and the pedestal animation. Rewards covers the bench labels: visibility, text size, and the title and description colours. Colours holds the five pedestal and number colours, plus multi-colour upgrades and upgrade lines.

Drag a slider on its track, or click the number to type a value. These are the same settings the old menu used, so an existing settings file keeps its values.

---

squirrelrat
