# pxd Hardware Monitor: Microsoft Store listing

Copy these into Partner Center › pxd Hardware Monitor › Store listings › English.

## Product name
pxd Hardware Monitor

## Price
Free. No add-ons.

## Short description (under 100 characters)
Temperatures, fans, clocks and power, and whether heat or power is slowing the PC.

## Description

For CPU temperatures and motherboard fans this app needs PawnIO, a free driver from pawnio.eu that isn't made by pxd or Microsoft. The app works without it for graphics card, memory, drive and battery readings.

Is the PC slowing itself down? The verdict at the top checks every second for heat and power limits on the processor and graphics card.

Every sensor is listed with now, lowest, highest and average, and a 10-minute graph. Set your own warning levels, and log everything to a CSV file for a spreadsheet.

pxd Hardware Monitor is free, with every feature included. No account, no subscription, no ads.

## Features (max 20)
1. Throttling verdict: heat, power limit or neither
2. CPU and GPU temperature, clock and power
3. Fans and voltages
4. Lowest, highest and average for every sensor
5. 10-minute graph
6. Your own warning levels
7. Log to a CSV file
8. Never installs a driver itself
9. Send feedback from the app and follow your ticket
10. Free: no account, no ads

## Search terms (max 7)
temperature · CPU · GPU · fan speed · sensors · throttling · hardware monitor

## Screenshots
From docs/screenshots: no-pawnio.png, overview.png, power-limit.png

## What's new in this version
First release on the Microsoft Store.

## Category
Utilities & tools

## Age rating (IARC)
No violence, sex, language, gambling or user interaction; no location; no digital purchases.
Expected: 3+ / Everyone.

## Privacy policy URL
https://pxdtek.com/apps/privacy

## Product declarations
- Tick "allows users to make purchases, but does not use the Microsoft Store commerce system": the "Support pxd" button
  opens a donation page (ko-fi.com/pxdtek). Nothing is unlocked by it.

## Notes for certification
Full-trust desktop app (runFullTrust). Uses the open-source LibreHardwareMonitor library. CPU and motherboard sensors need the third-party PawnIO driver, disclosed at the start of the description; the app neither includes nor installs it, only links to its official page. Drive and CPU sensors need Run as administrator. To test without either: graphics card, memory and battery readings still show.
unvirtualizedResources: the sensor logs it writes are opened with other programs, so they must be real files in AppData.
The "Support pxd" button opens a donation page (ko-fi.com/pxdtek) in the browser; nothing is sold or unlocked. "Send feedback" sends only what the user writes. No account is needed.
