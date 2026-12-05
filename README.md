# Retainer Price Helper

A Dalamud plugin (API 15) for FFXIV that helps you price and manage your retainer sales.
**It never lists, reprices, moves or discards anything by itself.** You always make the final click.

## Features

| Where | What it does |
|---|---|
| **Price Helper popup** | Appears when the game's "set price" window opens. Shows current listings, recent sales and a suggested price (never below your minimum). **Fill price box** types the price in. You check it and press Confirm. |
| **Retainers page** | Every character's retainers from **AutoRetainer**'s saved data: venture timers, gil, listing counts, plus how many listings are undercut. Read-only: it never controls AutoRetainer. |
| **Listings tab** | Every retainer's listings, the lowest competing price, and which ones are undercut. |
| **Undercut alerts** | Every 20 minutes (configurable) it tells you in chat which listings have been undercut. `/rph check` checks right away. |
| **What to sell tab** | Scans your bags, saddlebag and retainers, then ranks items by market value. |
| **Inventory tab** | Searchable list of everything in your bags, equipped gear, armoury chest, saddlebag, FC chest and each retainer. |
| **Cleanup tab** | To-do list: stacks to combine, items spread across places, duplicate gear, old gear, items worth more at a vendor, and valuable items sitting in storage. Includes the game's built-in `/isort` macro and a reminder about **Entrust Duplicates**. |
| **Sales tab** | Records retainer sales from chat and shows gil earned today, this week, this month and your best sellers. |

Prices come from [Universalis](https://universalis.app) for your **home world**.

## Add it to the game

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this link into the empty box, click **+**, make sure the checkbox next to it is ticked, then click **Save and Close**:

   ```
   https://raw.githubusercontent.com/DemonicSiren/RetainerPriceHelper/main/repo.json
   ```

3. Type `/xlplugins`, search for **Retainer Price Helper** and click **Install**.
4. Type `/rph` to open it.

Updates arrive through `/xlplugins` like any other plugin.

> This is a third-party plugin. Square Enix's terms don't allow third-party tools, so use it at your own risk and don't mention it in game.

## Build it yourself (dev plugin)

1. Build: `dotnet build -c Release` in this folder. Output: `bin\Release\RetainerPriceHelper.dll`.
2. In game, type `/xlsettings` → **Experimental** tab → **Dev Plugin Locations**.
   Paste the full path to `bin\Release\RetainerPriceHelper.dll`, click **+**, then **Save and Close**.
3. Type `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable **Retainer Price Helper**.
4. Type `/rph` to open it.

## First-time setup in game

The game only loads some inventories when you open them, so do this once:

- At a summoning bell, open **each retainer's inventory** and **sell list**.
- Open your **saddlebag** and the **FC chest** (if you have access).

After that, the plugin updates whenever you open them again.

## Things to test first

- **Fill price box**: after it fills the price, check the number in the game window before pressing Confirm.
  If the game ignores the filled number, the price is also copied: click the price box and press Ctrl+V.
- **Sales tracking** reads the English "has sold for ... gil" message. Other client languages won't record sales yet.
