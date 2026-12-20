---
title: "Moving My Small-to-Medium Web Apps from SvelteKit + Bun to .NET (Native AOT)"
published: 2026-12-20
description: "Back in September I wrote about consolidating on SvelteKit + Bun + SQLite, but in December I moved the servers of the web apps I build on my own to ASP.NET Core + RazorSlices + Native AOT. Here's how I split things between .NET and TypeScript, how I moved them, the image size and memory numbers, and what changed around SQLite and the UI."
image: ""
tags: [".NET", "Native AOT", "RazorSlices", "SQLite", "Side Projects"]
category: "Web Development"
draft: false
sourceHash: "b742af2c7b9a8fe5"
---

In September I wrote a post called "Consolidating My Small-to-Medium Web Apps on SvelteKit + Bun + SQLite", and three months later the stack has changed.  
In December I moved the servers of almost all the web apps I build on my own to ASP.NET Core + RazorSlices + Native AOT.

Most of the old post was out of date, so I replaced it with this one. Its old URLs now redirect here.

## Overview

Here's the current stack.

- The server is ASP.NET Core Minimal API + [RazorSlices](https://github.com/DamianEdwards/RazorSlices), published with Native AOT
- The database is still SQLite, with Microsoft.Data.Sqlite as the driver
- UI behavior is plain TypeScript with no framework
- The runtime image is the chiseled `runtime-deps` image (no shell; some use chiseled-extra, which includes ICU)
- C# tests use MSTest

These are the ones I moved this time.

|                                               | What it does                                           | PRs                                                                                                  |
| --------------------------------------------- | ------------------------------------------------------ | ---------------------------------------------------------------------------------------------------- |
| [Todoroku](https://tk.doany.io/?from=blog-dotnet)              | Ledger for used car dealers                            | Private                                                                                              |
| [tamasagashi](https://ts.doany.io/)           | Browser for a vehicle master database from public data | Private                                                                                              |
| [lgtm](https://l.doany.io/)                   | Generating and sharing LGTM images                     | [#365](https://github.com/danything/lgtm/pull/365), [#367](https://github.com/danything/lgtm/pull/367) |
| [yuzuriha](https://y.doany.io/)               | Shows free (0 yen) properties on a map                 | [#93 and others](https://github.com/danything/yuzuriha/pull/93)                                             |
| [worklog](https://github.com/5ym/worklog)     | Drafts timesheets and daily reports from API logs      | [#14 and others](https://github.com/5ym/worklog/pull/14)                                                  |

Before these I had already moved [noren](https://github.com/5ym/noren) (formerly mogiri) and the comment server yosegaki (now merged into the site), and around the same time I moved the company site and this blog (both formerly Astro) to the same stack ([the post on moving the blog to .NET](/en/blog/blog-on-dotnet/)). The chatbot [aizuchi](https://github.com/danything/aizuchi) was .NET from the start, and the home phone system [koukan](https://github.com/danything/koukan), still in progress, is .NET too.  
yuzuriha was plain Bun rather than SvelteKit before, and has no database. sonae and ashi are still being moved, and the main denpa app is still on SvelteKit.

## Why .NET

First, type safety.  
Native AOT also reduces the attack surface. Security risks have been high lately, so I care about this.  
Smaller container images and less transfer matter a lot too. I deploy mechanically and often, so the transfer on every deploy adds up.

## How I split things

Even back in September, I was writing heavy or long-running things in .NET, like denpa's tuner agent.  
In December I widened that and settled on a split: servers, long-running things and things I distribute (web apps, agents, CLIs) are .NET with Native AOT, while throwaway scripts, CI steps and IaC are TypeScript (Bun).

I don't use .NET for scripts because running them with the JIT, as in `dotnet run app.cs`, means a heavy SDK and slow startup.

### Why not Blazor

The usual choice for UI in .NET is Blazor, but Blazor running inside ASP.NET Core doesn't support Native AOT.  
I first rewrote noren with Blazor's static SSR, then moved it to RazorSlices less than a week later to get AOT. RazorSlices compiles `.cshtml` into classes at build time, so it needs no reflection and AOT works.  
AOT support for Blazor running inside ASP.NET Core is among the candidates in the .NET 12 planning ([dotnet/aspnetcore#51598](https://github.com/dotnet/aspnetcore/issues/51598)). If it lands, I could carry the backend's type safety over to the front end too, so I'll revisit this then.

## How I moved them

For every app, rather than swapping it out in one go, I ran the old (Bun) and new (.NET) versions side by side, and confirmed they gave the same results before switching.

- lgtm: 124 read API requests and 54 write API steps all matched. The CLIP embeddings for 45 images matched bit for bit too
- Todoroku: after running 222 GETs and 66 POSTs, every database table matched
- tamasagashi: the SQLite database built at build time has the same contents as before
- yuzuriha: I froze the old version's output as golden files, and a test checks that the .NET version produces the same output
- Visually, I compared screenshots pixel by pixel

The bigger ones were split into several PRs, and only one PR near the end switched the production image. Wherever the comparison found a difference, I either fixed it or wrote it down in the PR as a "behavior difference".

## On the numbers

Image size and memory look roughly like this. Each app was measured differently, so they aren't meant to be compared across apps.

|             | Image (old → new)        | Memory (old → new)                       |
| ----------- | ------------------------ | ---------------------------------------- |
| worklog     | 106MB → 35.7MB           | 63.0MB → 51.0MB (RSS after 4200 requests)    |
| yuzuriha    | 106MB → 35.2MB           | 77.6MiB → 23.7MiB (after 30 requests per URL; the new one only serves, as collection moved to a CronJob) |
| Todoroku    | 117MB → 86MB             | 77.6MiB → 52.4MiB (after 10 passes over 222 pages; the old one kept growing) |
| tamasagashi | 224MB → 189MB (incl. DB) | 28MB → 103MB (after 2000 requests)           |
| lgtm        | 259MB → 160MB (incl. model) | 280–305MB → 246MB (after a CLIP grouping run)       |

Every image got smaller. Memory after load went down for most of them, but it went up for tamasagashi. That one is a loss for .NET. For Todoroku and tamasagashi, .NET uses more memory right from startup.  
As for speed, 2000 requests (20 in parallel) to tamasagashi went from 21.2 seconds to 3.2, and five passes over the 222 pages on Todoroku went from 7.3 seconds to 3.1. lgtm's CLIP work is about the same per image and a little slower when run in bulk.

## On SQLite

I kept the existing databases usable as is, with no data migration.

For the driver, I compared the candidates and picked Microsoft.Data.Sqlite because it works with AOT and I was already using it in yosegaki. The comparison table is in [lgtm#365](https://github.com/danything/lgtm/pull/365).

I don't use an ORM. Mapping rows to types is handled by a small function of my own.

The limits are that writes go through a single writer and you can't scale horizontally. I still think that, at this size, running PostgreSQL is more overhead than it's worth.

## On the UI

I dropped SvelteKit-style client-side (SPA) navigation and went with plain pages where the server returns HTML.

lgtm and tamasagashi are the exception: they use a small script of my own that fetches the HTML when you click a link and swaps the content. lgtm's `nav.ts` is about 150 lines with no dependencies.

The UI code is plain TypeScript that acts on the `data-*` attributes the server puts out. A single `<script type="module">` line runs all of it.  
In lgtm, I replaced Svelte's scoped CSS with `@scope` and added `:not(._)` to match Svelte's specificity. For CSS I'm still using Blades (the successor to Pico CSS).

## On Bun

I didn't drop Bun; it's gone from the servers and remains for building and testing the UI, and in scripts. The UI build runs lint and type checks, then `bun build --minify` bundles the TS and CSS, and the output goes into the image. Bun isn't in the runtime image.

Problems like the app only starting under Bun, or trouble from a Bun version mismatch between my local machine and the container, are gone from the apps I moved.

## Pitfalls

Here's what gave me trouble with the move.

- Stripe.net produces AOT warnings  
  It relies on Newtonsoft.Json and reflection. Todoroku never used Stripe.net and noren dropped it; both call the API directly with HttpClient.
- The runtime image has no ICU  
  Chiseled has neither ICU nor tzdata, so where I need exactly the same normalization and Japanese sorting as the old (JS) `normalize` and `localeCompare` I use `chiseled-extra` (about 41MB bigger than chiseled), and where that isn't needed I normalize with my own code. For time zones, worklog copies just the zoneinfo files.
- Vite's HMR is gone  
  For lgtm, I now build the image and run it even to look at the UI locally.
- Building arm64 images is slow  
  The SDK's AOT image couldn't cross-compile to arm64 out of the box, so worklog builds under emulation and takes longer.

## On AI

As with the last post, I had Claude write almost all of this rewrite, including the comparison tools.

## Summary

- Moved the servers of almost all the web apps I build on my own to ASP.NET Core + RazorSlices + Native AOT
- The database is still SQLite, with Microsoft.Data.Sqlite and no ORM
- Every image got smaller. Memory after load went down for most, but up for some
- The UI is plain TypeScript. Bun remains in the build and test stages, and in scripts
- When moving, run old and new side by side and compare before switching

Now that web apps and long-running things are all on the same .NET, I'll probably start the next thing this way too. If you have any thoughts on this setup, I'd appreciate a comment.
