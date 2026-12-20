---
title: "Moving This Blog to ASP.NET Core (Native AOT) under doany.io/blog/"
published: 2026-12-20
description: "This blog used to run on b.doany.io as a static Astro site. I rebuilt it inside the same ASP.NET Core + RazorSlices + Native AOT app as the company site and moved it to doany.io/blog/. Here's what I did about rendering posts, redirecting old URLs, and prefetching and page transitions."
image: ""
tags: [".NET", "ASP.NET Core", "Native AOT", "RazorSlices", "View Transitions"]
category: "Web Development"
draft: false
sourceHash: "98947fcf77b89fb4"
---

Until now this blog ran on `b.doany.io` as a static site based on Fuwari, an Astro theme. The company site (`doany.io`) was also Astro + Bun, in a separate repository.  
I rewrote the company site in ASP.NET Core + RazorSlices + Native AOT, and the next day rebuilt the blog inside the same app and moved it to `doany.io/blog/`.

The post that used to be here, "Rebuilding This Site with Astro + k3s", no longer matched the setup at all, so I replaced it with this one. Its old URLs now redirect here.

::github{repo="danything/site"}

## The big picture

```
Posts (Markdown) ── blog/posts/*.md, blog/posts-en/*.md
  ↓ docker build (multi-stage)
Bun stage: minify the CSS and TS / draw an OG image per post
.NET stage: tests → dotnet publish (Native AOT)
  ↓ a single executable on the chiseled runtime-deps image
  ↓ GitHub Actions → ghcr.io → commit the new tag into the manifest
Argo CD syncs → Cilium Gateway → Cloudflare → readers
```

The biggest change from the old setup is that it's no longer static files but a server app. That said, every post is rendered once at startup and kept in memory, so no Markdown is read per request.

## The company site came first

I started with the company site ([#95](https://github.com/danything/site/pull/95)), replacing the Bun server and the Astro pages with a single ASP.NET Core Minimal API + RazorSlices executable.

I ran the old and new images side by side and compared the status and headers of 46 routes (every page, redirects, 404s and so on) and 11 kinds of responses from the contact API. For the visuals I took 36 full-page Playwright screenshots (9 pages × desktop/mobile × light/dark): 31 differed by 0 px, and the remaining 5 were timing differences during loading that showed up on different shots each run.

Here's how the image changed (these numbers are for the company site alone, before the blog was added):

|                          | Old (bun --compile) | New (AOT + chiseled) |
| ------------------------ | ------------------- | -------------------- |
| Image (gzipped)          | 51.1 MB             | 14.5 MB              |
| Image (extracted)        | 107 MB              | 31.5 MB              |
| Startup (run → healthz 200) | 326 ms           | 314 ms               |

Memory, on the other hand, went up from 5.3 MiB to 19.2 MiB.

## Putting the blog into the same app

The blog followed the next day in [#100](https://github.com/danything/site/pull/100). The design is written up in [docs/blog.md](https://github.com/danything/site/blob/main/docs/blog.md).

The posts are the same Markdown as before: 11 in Japanese and 11 English translations, with the same frontmatter. At startup the app turns all of them into HTML with Markdig, renders the pages, and keeps them in memory. ETags and brotli-compressed copies are served by the same mechanism as the company pages.  
Only search and draft previews are rendered per request.

The look is now one site with the company pages: the header, footer, light/dark switch and fonts are all shared. I dropped Fuwari's hue picker.

### Dependencies added

I added two: Markdig (Markdown) and TextMateSharp (syntax highlighting). Together with RazorSlices from the company-site rewrite, the app uses three packages.  
I compared candidates for both; the comparison tables are in the description of #100.

The frontmatter only uses flat `key: value` pairs and arrays, so I parse it myself instead of pulling in a YAML library.

### Syntax highlighting

In the Astro days, shiki produced the HTML at build time. Now the server renders it, so I needed something that runs on .NET and passes Native AOT.

TextMateSharp dropped the native oniguruma dependency in 3.x, and I confirmed in a prototype that it runs with zero AOT warnings before adopting it. Grammars and themes are embedded from tm-grammars and tm-themes, the same sources shiki uses, only for the languages I need.

I switched themes along the way. I started with `github-dark`, but its comment color failed axe's `color-contrast` check on the dark background, so I moved to `github-*-default`.  
TextMateSharp couldn't load the `*-default` themes as-is, though. The cause is that their `colors` values are arrays, so the app strips `colors` before loading. This is already fixed upstream ([danipen/TextMateSharp#158](https://github.com/danipen/TextMateSharp/pull/158)), and the workaround can go once the release after 3.0.2 is out.

### Search and OG images

Full-text search no longer uses Pagefind; the server does it. It's an AND search over space-separated words, ranked by title, then tags, then body, with `<mark>` in the body excerpt. No JavaScript. With a few dozen posts, scanning all of them each time is enough.

The per-post OG images are drawn with takumi, as before, in the Bun stage of the Docker build and baked into the image. The server never draws images.

## Redirecting old URLs

This is the blog's third set of URLs: `doany.io/blog/<slug>` from the Next.js days, `b.doany.io/posts/<slug>/` from the Astro days, and now `doany.io/blog/<slug>/`.  
Every old URL reaches its destination in a single 301, with no chains ([#101](https://github.com/danything/site/pull/101) makes this app serve `b.doany.io` too).

```console
$ curl -sI https://b.doany.io/posts/truck/ | grep -i location
location: https://doany.io/blog/truck/?from=b
```

There's a reason for the `?from=b`. While the blog lived on `b.doany.io`, the company site sent unknown paths to the same path on `b.doany.io` with a 301. Browsers may keep a 301 forever, so redirecting straight back from `b.doany.io` to `doany.io` would bounce back and forth in browsers that remember the old 301. Adding a query makes the target a different URL and avoids the loop. The page's canonical URL has no `?from=b`.

Other things I took care of:

- The 15 posts I deliberately deleted return 410 on both old and new URLs instead of redirecting
- Unknown paths return 404 (they used to be sent to `b.doany.io`)
- The RSS `guid` keeps the string from the `b.doany.io` days; changing it would make every post show up as new for subscribers
- Comment thread keys don't change either (I didn't rewrite any comment data)
- `b.doany.io` keeps serving its old sitemap for a year so Google picks up the redirects sooner

The tests check that every old URL from the old sitemap, the old Caddyfile and the company site's redirects lands on a 200 or 410 in one hop, and that every redirect from `b.doany.io` carries `from=b`. Running the image and requesting the 30 URLs in the old sitemap on both `b.doany.io` and `doany.io` also got a single 301 to a 200 for all of them.

### Switching over with HTTPRoute order

For the `b.doany.io` cutover I relied on a Gateway API rule: when two HTTPRoutes claim the same hostname, the older one wins.  
So adding a `b.doany.io` HTTPRoute to the new app doesn't switch anything by itself; the switch happens when, after confirming the sync, I remove the old blog's Deployment, Service and HTTPRoute. The moment of cutover is a single PR merge (the one removing the old side), which kept the procedure simple.

## Prefetching and page transitions

These existed in the Astro days too; I unified them across the company site and the blog.

### Speculation Rules

The browser's Speculation Rules load pages on the site before they're opened.

- prefetch (fetch the HTML only) with `eager` for every link on the page
- prerender (render in the background too) with `moderate`, only for links under a finger or mouse pointer

The old blog used `eager` for prerender as well, but rendering everything in the background uses too much CPU and bandwidth, so I limited it to links you're likely to click.  
Some things are left out. Search is excluded from prerender, and the contact page is prefetch only: rendering it in the background would create the bot check (Turnstile) widget before it's shown, and its token could expire by the time you open the page. The comment embed also waits until the page is actually shown instead of loading during prerender.

### View Transitions

Page transitions use cross-document View Transitions, written in CSS only.

```css
@media (prefers-reduced-motion: no-preference) {
  @view-transition {
    navigation: auto;
  }
}
```

The header stays put, the old content fades out briefly and the new one rises in, and the underline in the navigation slides from its previous position. With reduced motion turned on, or in browsers without support, pages just switch normally.

Cross-document View Transitions only work within the same origin. While the blog was on `b.doany.io`, moving between the company pages and the blog didn't get them. Now that everything is on `doany.io`, going from a company page to the blog keeps the header in place and slides the navigation underline to "Blog". Likewise, Speculation Rules can now prefetch blog posts from the company pages.

## What I checked

- 105 MSTest tests (old URLs, canonical and hreflang, RSS, sitemaps, ETags and more)
- axe-core (WCAG 2.1 AA + best-practice) on the index, posts (Japanese and English), archive, search, profile, 404 and the home page, in light and dark: 0 issues
- For each post, the number of headings, code blocks, tables and callouts matches the old blog

## Wrap-up

The blog went from a static site to a server app, but writing a post and pushing it still publishes it. Now that it's one site with the company pages, there's one place to fix things.  
The CI around it (translation, the newsletter, Zenn sync and so on) is next to move over from the old blog repository.

All the source code is public on [GitHub](https://github.com/danything/site). If anything catches your eye, I'd appreciate a comment.
