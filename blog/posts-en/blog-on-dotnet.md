---
title: "Moving This Blog to .NET (Native AOT) under doany.io/blog/"
published: 2026-12-20
description: "This blog used to run on b.doany.io as a static Astro site. I rebuilt it inside the same ASP.NET Core + RazorSlices + Native AOT app as the company site and moved it to doany.io/blog/. Here's how posts are generated, how old URLs are redirected, and what I did about prefetching and page transitions."
image: ""
tags: [".NET", "ASP.NET Core", "Native AOT", "RazorSlices", "View Transitions"]
category: "Web Development"
draft: false
sourceHash: "812a19497e2bdbe9"
---

For the first time in a while, this one's about the blog itself.  
This blog ran on `b.doany.io` as a static site based on Fuwari, an Astro theme, but I've rebuilt it inside the same .NET app as the company site (`doany.io`) and moved it to `doany.io/blog/`.

The post that used to be here, "Rebuilding This Site with Astro + k3s", was almost entirely out of date, so I replaced it with this one. Its old URLs now lead here.

::github{repo="danything/site"}

## Overview

Here's the flow:

```
Posts (Markdown) ── blog/posts/*.md, blog/posts-en/*.md
  ↓ docker build (multi-stage)
Bun stage: minify the CSS and TS / draw an OG image per post
.NET stage: dotnet publish (Native AOT)
  ↓ a single executable on the chiseled runtime-deps image
  ↓ GitHub Actions → ghcr.io → commit the new tag into the manifest
Argo CD syncs → Cilium Gateway → Cloudflare → readers
```

The big change is that it's no longer static files but a server app.

## Rewriting the company site first

The company site was also Astro + Bun, so I first rewrote it in ASP.NET Core Minimal API + RazorSlices ([#95](https://github.com/danything/site/pull/95)). These days I'm moving the things I run on servers to .NET Native AOT, and this is part of that.

I ran the old and new images side by side and compared the status and headers of 46 URLs (every page, redirects and so on) and 11 kinds of responses from the contact API. For the visuals I took 36 Playwright screenshots (9 pages × desktop/mobile × light/dark). 31 differed by 0px, and the remaining 5 differed because of loading timing, on different shots each time.

The image size and startup time came out like this (company site alone, before the blog was added):

|                             | Old (bun --compile) | New (AOT + chiseled) |
| --------------------------- | ------------------- | -------------------- |
| Image (gzipped)             | 51.1 MB             | 14.5 MB              |
| Image (extracted)           | 107 MB              | 31.5 MB              |
| Startup (run → healthz 200) | 326 ms              | 314 ms               |

Memory, on the other hand, went up from 5.3MiB to 19.2MiB. That one's a plain loss.

## Adding the blog

The blog went in the next day ([#100](https://github.com/danything/site/pull/100)). The design is in [docs/blog.md](https://github.com/danything/site/blob/main/docs/blog.md).

The posts are the same Markdown as before: 11 in Japanese and 11 English translations, and the frontmatter works as-is. At startup the app turns all of them into HTML with Markdig, generates the pages and keeps them in memory. ETags and brotli are handled the same way as the company pages.  
Only search and draft previews are generated per request.

The look is now one site with the company pages. The header, footer, light/dark switch and fonts are all shared, and I dropped Fuwari's hue picker.

### Dependencies

I only added two: Markdig (Markdown) and TextMateSharp (syntax highlighting). Together with RazorSlices from the company site, the app depends directly on three packages.  
I compared candidates for both before deciding; the tables are in #100.

The frontmatter only uses flat `key: value` pairs and arrays, so I parse it myself instead of adding a YAML library.

### Syntax highlighting

In the Astro days shiki produced the HTML at build time, but now the server produces it, so I needed something that runs on .NET and passes Native AOT.

TextMateSharp dropped native oniguruma in 3.x, and I built a quick prototype to confirm it runs with zero AOT warnings before adopting it. Grammars and themes are embedded from tm-grammars and tm-themes, the same sources shiki uses, only for the languages I need.

I switched themes once along the way. I started with `github-dark`, but its comment color failed axe's `color-contrast` check on the dark background, so I moved to `github-*-default`.  
TextMateSharp couldn't load the `*-default` themes as-is, though. The cause is that their `colors` values are arrays, so the app strips `colors` before loading. It's already fixed upstream ([danipen/TextMateSharp#158](https://github.com/danipen/TextMateSharp/pull/158)), so the workaround can go once the release after 3.0.2 is out.

### Search and OG images

Full-text search no longer uses Pagefind; the server does it. It's just an AND search over space-separated words, ranking title matches higher, with `<mark>` in the body excerpt. No JavaScript. With only a dozen or so posts, scanning all of them every time is plenty fast.

The per-post OG images are drawn with takumi as before, in the Bun stage of the Docker build, and baked into the image. The server doesn't draw images.

## Redirecting old URLs

There are three kinds of old URLs: `doany.io/blog/<slug>` from the Next.js days, and `doany.io/posts/<slug>/` and `b.doany.io/posts/<slug>/` from the Astro days.  
Every old URL gets to its destination in a single 301 with no chains ([#101](https://github.com/danything/site/pull/101) makes this app serve `b.doany.io` too).

```console
$ curl -sI https://b.doany.io/posts/truck/ | grep -i location
location: https://doany.io/blog/truck/?from=b
```

There's a reason for the `?from=b`. While the blog lived on `b.doany.io`, the company site sent unknown paths to the same path on `b.doany.io` with a 301. Browsers may keep a 301 forever, so redirecting straight back from `b.doany.io` to `doany.io` would bounce back and forth in browsers that remember the old one. Adding a query makes the target a different URL and avoids the loop. The page's canonical URL has no `?from=b`.

Other things I took care of:

- The 15 posts I deliberately deleted return 410 on both old and new URLs instead of redirecting
- Unknown paths return 404 (they used to be sent to `b.doany.io`)
- The RSS `guid` stays as it was in the `b.doany.io` days; changing it would make every post show up as new for subscribers
- Comment thread keys don't change either
- `b.doany.io` keeps serving its old sitemap for a year so Google picks up the redirects sooner

Tests check that every old URL from the old sitemap, the old Caddyfile and the company site's redirects lands on a 200 or 410 in one hop.

### The cutover

For the `b.doany.io` cutover I used a Gateway API rule: when two HTTPRoutes have the same hostname and the same path match (both all of `/`), the older one wins.  
So adding a `b.doany.io` HTTPRoute to the new app doesn't switch anything by itself. The switch happens when, after confirming the sync, I remove the old blog's Deployment, Service and HTTPRoute. The moment of cutover comes down to merging one PR that removes the old side, which made the procedure a lot simpler.

## Prefetching and page transitions

These existed in the Astro days too; I lined them up across the company site and the blog.

### Speculation Rules

The browser's Speculation Rules load pages on the site before they're opened.

- prefetch (fetch the HTML only) with `eager` (when you briefly hover a link, or for links visible on screen on phones)
- prerender (render in the background too) with `moderate` (on a PC, when you hover a link for about 0.2 s)

The old blog used `eager` for prerender as well, but that renders in the background often and uses CPU and bandwidth, so I narrowed it to hovering a bit longer (`moderate`).  
Some things are left out. Search isn't speculated at all, and the contact page is prefetch only: rendering it in the background would create the bot check (Turnstile) widget before it's shown, and its token could expire by the time you open the page. The comment section also waits until the page is actually opened instead of loading during prerender.

### View Transitions

Page transitions use cross-document View Transitions, written in CSS only.

```css
@media (prefers-reduced-motion: no-preference) {
  @view-transition {
    navigation: auto;
  }
}
```

The header stays put, the old content fades out briefly and the new one rises in, and the underline in the navigation slides over from its previous position. With reduced motion turned on, or in browsers without support, pages just switch normally.

Cross-document View Transitions only work within the same origin. While the blog was on `b.doany.io`, they didn't work between the company pages and the blog. Now that everything is on `doany.io`, going from a company page to the blog keeps the header in place and slides the navigation underline to "Blog".  
I think this is the most visible change from putting everything together.

## What I checked

- A little over 100 tests (old URLs, canonical and hreflang, RSS, sitemaps, ETags and more)
- axe-core (WCAG 2.1 AA + best-practice) on the index, posts (Japanese and English), archive, search, profile, 404 and the home page, in light and dark: 0 issues
- For each post, the number of headings, code blocks, tables and callouts matches the old blog

## Wrap-up

- The blog went from a static site to a .NET server app, with every post turned into HTML once at startup
- The only added dependencies are Markdig and TextMateSharp
- Every old URL is a single 301, with `?from=b` on anything coming from `b.doany.io`
- Being on the same origin, prefetching and View Transitions now work between the company pages and the blog

Writing a post and pushing it still publishes it, and now that it's one site with the company pages, there's one place to fix things. The CI around it (translation, the newsletter, Zenn sync and so on) is next to move over from the old blog repository.  
All the source code is public on [GitHub](https://github.com/danything/site). If anything about the setup catches your eye, I'd appreciate a comment.
