<!--
    Copyright © 2026 Travelonium AB

    This file is part of Arcadeia.

    Arcadeia is free software: you can redistribute it and/or modify
    it under the terms of the GNU Affero General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Arcadeia is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
    GNU Affero General Public License for more details.

    You should have received a copy of the GNU Affero General Public License
    along with Arcadeia. If not, see <https://www.gnu.org/licenses/>.
-->

<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { useData } from 'vitepress'
import { external, icon } from './icons'
import previewVideo from '../../docs/assets/introduction-video-preview.mp4'

// the headline, the tagline and the buttons are told in the front matter of index.md
const { frontmatter } = useData()

const video = ref<HTMLVideoElement | null>(null)
const playing = ref(false)

// whether the visitor wants the preview playing, which pausing it by hand says they don't
let wanted = true
let visible = true
let observer: IntersectionObserver | undefined

function sync() {
    const element = video.value
    if (!element) return
    if (wanted && visible) element.play().catch(() => { })
    else element.pause()
}

function toggle() {
    wanted = !playing.value
    sync()
}

onMounted(() => {
    const element = video.value
    if (!element) return
    // an attribute set while hydrating isn't enough for a browser to allow the autoplay
    element.muted = true
    // the preview stays still until asked to play for those who prefer less motion
    wanted = !window.matchMedia('(prefers-reduced-motion: reduce)').matches
    // and rests while it is scrolled out of sight
    observer = new IntersectionObserver(([entry]) => {
        visible = entry.isIntersecting
        sync()
    }, { threshold: 0.15 })
    observer.observe(element)
})

onBeforeUnmount(() => observer?.disconnect())
</script>

<template>
    <section v-if="frontmatter.intro" class="hero">
        <div class="wash" aria-hidden="true"></div>
        <div class="dots" aria-hidden="true"></div>

        <div class="intro">
            <p v-if="frontmatter.intro.eyebrow" class="eyebrow">
                <img src="/icon.svg" alt="" width="18" height="18">
                {{ frontmatter.intro.eyebrow }}
            </p>
            <h1 class="headline">
                {{ frontmatter.intro.title }}
                <span v-if="frontmatter.intro.highlight" class="mark">{{ frontmatter.intro.highlight }}</span>
            </h1>
            <p class="tagline">{{ frontmatter.intro.tagline }}</p>
            <div class="actions">
                <a
                    v-for="action in frontmatter.intro.actions"
                    :key="action.link"
                    class="action"
                    :class="action.theme"
                    :href="action.link"
                    :target="external(action.link) ? '_blank' : undefined"
                    :rel="external(action.link) ? 'noopener noreferrer' : undefined"
                >
                    <span class="glyph" aria-hidden="true" v-html="icon(action.icon)"></span>
                    {{ action.text }}
                </a>
            </div>
        </div>

        <div class="showcase">
            <h2 id="preview-title" class="label">See dynamic thumbnails in action</h2>
            <div class="stage">
                <div class="glow" aria-hidden="true"></div>
                <div class="window">
                    <video
                        ref="video"
                        :src="previewVideo"
                        poster="/media-preview.jpg"
                        title="Arcadeia media browsing and dynamic thumbnail preview"
                        width="1280"
                        height="720"
                        muted
                        loop
                        playsinline
                        preload="metadata"
                        @play="playing = true"
                        @pause="playing = false"
                    ></video>
                    <button
                        type="button"
                        class="toggle"
                        :aria-label="playing ? 'Pause the preview' : 'Play the preview'"
                        @click="toggle"
                    >
                        <span class="glyph" aria-hidden="true" v-html="icon(playing ? 'pause-fill' : 'play-fill')"></span>
                    </button>
                </div>
            </div>
            <p class="caption">
                Explore sample clips featuring wildlife, landscapes and people in the
                <a href="https://demo.arcadeia.org/Uploads/" target="_blank" rel="noopener noreferrer">demo library</a>,
                or <a href="/docs/getting-started.html">install your own instance</a>.
                The demo is shared; use your own instance for personal media.
            </p>
        </div>
    </section>
</template>

<style scoped>
.hero {
    position: relative;
    isolation: isolate;
    /* drawn from under the navigation bar down, as the hero of the default theme is */
    margin-top: calc((var(--vp-nav-height) + var(--vp-layout-top-height, 0px)) * -1);
    padding: calc(var(--vp-nav-height) + var(--vp-layout-top-height, 0px) + 56px) 24px 0;
    overflow-x: clip;
    text-align: center;
}

/* the colors of the logo, washed over the top of the page as they are in the application */
.wash {
    position: absolute;
    z-index: -2;
    inset: 0 0 auto 0;
    height: min(880px, 100%);
    opacity: var(--arc-wash);
    background:
        radial-gradient(42% 58% at 10% 0%, var(--arc-blue), transparent 72%),
        radial-gradient(34% 46% at 48% -6%, var(--arc-yellow), transparent 72%),
        radial-gradient(42% 58% at 90% 0%, var(--arc-red), transparent 72%),
        radial-gradient(26% 34% at 72% 44%, var(--arc-green), transparent 72%);
    -webkit-mask-image: linear-gradient(#000 35%, transparent);
    mask-image: linear-gradient(#000 35%, transparent);
}

.dots {
    position: absolute;
    z-index: -1;
    inset: 0 0 auto 0;
    height: 720px;
    background-image: radial-gradient(circle at center, var(--arc-dot) 1px, transparent 1.5px);
    background-size: 26px 26px;
    background-position: 50% 0;
    -webkit-mask-image: radial-gradient(ellipse 62% 58% at 50% 34%, #000 10%, transparent 72%);
    mask-image: radial-gradient(ellipse 62% 58% at 50% 34%, #000 10%, transparent 72%);
}

.intro {
    max-width: 900px;
    margin: 0 auto;
}

.eyebrow {
    display: inline-flex;
    align-items: center;
    gap: 9px;
    margin: 0 0 28px;
    padding: 6px 15px 6px 10px;
    border: 1px solid var(--arc-hairline);
    border-radius: 999px;
    background: color-mix(in srgb, var(--arc-surface) 72%, transparent);
    box-shadow: var(--arc-shadow-sm);
    -webkit-backdrop-filter: blur(10px);
    backdrop-filter: blur(10px);
    color: var(--vp-c-text-2);
    font-size: 13px;
    font-weight: 500;
    line-height: 20px;
}

.eyebrow img {
    width: 18px;
    height: 18px;
}

.headline {
    margin: 0;
    color: var(--vp-c-text-1);
    font-size: clamp(2.6rem, 7.4vw, 5rem);
    font-weight: 700;
    line-height: 1.04;
    letter-spacing: -0.045em;
    text-wrap: balance;
}

/* the word that matters is underlined in the colors of the logo */
.mark {
    position: relative;
    display: inline-block;
}

.mark::after {
    content: '';
    position: absolute;
    left: 0.02em;
    right: 0.1em;
    bottom: -0.1em;
    height: 0.1em;
    border-radius: 999px;
    background: linear-gradient(90deg, var(--arc-red), var(--arc-yellow) 36%, var(--arc-green) 68%, var(--arc-blue));
    transform-origin: 0 50%;
}

.tagline {
    max-width: 640px;
    margin: 30px auto 0;
    color: var(--vp-c-text-2);
    font-size: clamp(1.05rem, 2.1vw, 1.3rem);
    line-height: 1.55;
    letter-spacing: -0.011em;
    text-wrap: balance;
}

.actions {
    display: flex;
    flex-wrap: wrap;
    justify-content: center;
    gap: 12px;
    margin-top: 36px;
}

.action {
    display: inline-flex;
    align-items: center;
    gap: 9px;
    height: 46px;
    padding: 0 22px;
    border: 1px solid var(--arc-hairline);
    border-radius: 999px;
    background: var(--arc-surface);
    box-shadow: var(--arc-shadow-sm);
    color: var(--vp-c-text-1);
    font-size: 15px;
    font-weight: 600;
    text-decoration: none;
    white-space: nowrap;
    transition: transform 0.25s var(--arc-ease), box-shadow 0.25s var(--arc-ease), border-color 0.25s, background-color 0.25s;
}

.action:hover {
    transform: translateY(-1px);
    border-color: var(--vp-c-border);
    box-shadow: var(--arc-shadow-md);
}

.action:active {
    transform: translateY(0);
}

.action.brand {
    border-color: transparent;
    background: linear-gradient(180deg, #2f86e6, var(--arc-accent));
    box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.28), 0 10px 26px -10px rgba(31, 116, 212, 0.75), 0 1px 2px rgba(16, 24, 40, 0.2);
    color: #fff;
}

.action.brand:hover {
    box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.28), 0 16px 32px -10px rgba(31, 116, 212, 0.85), 0 1px 2px rgba(16, 24, 40, 0.2);
}

.glyph {
    display: inline-flex;
}

.glyph :deep(svg) {
    width: 1.05em;
    height: 1.05em;
}

.showcase {
    max-width: 1152px;
    margin: 72px auto 0;
}

.label {
    margin: 0 0 22px;
    color: var(--vp-c-text-2);
    font-size: 12px;
    font-weight: 600;
    line-height: 20px;
    letter-spacing: 0.14em;
    text-transform: uppercase;
}

.stage {
    position: relative;
    perspective: 1800px;
}

/* the light the window of the preview throws on the page behind it */
.glow {
    position: absolute;
    z-index: -1;
    inset: -3% -2% -7%;
    border-radius: 40%;
    opacity: var(--arc-glow);
    background: conic-gradient(from 210deg at 50% 50%, var(--arc-blue), var(--arc-green), var(--arc-yellow), var(--arc-red), var(--arc-blue));
    filter: blur(72px);
}

.window {
    position: relative;
    padding: 8px;
    border: 1px solid var(--arc-hairline);
    border-radius: 24px;
    background: color-mix(in srgb, var(--arc-surface) 55%, transparent);
    box-shadow: var(--arc-shadow-lg);
    -webkit-backdrop-filter: blur(14px);
    backdrop-filter: blur(14px);
    transform-origin: 50% 0;
}

.window video {
    display: block;
    width: 100%;
    height: auto;
    aspect-ratio: 16 / 9;
    border-radius: 16px;
    background: #f6f7f9;
    box-shadow: 0 0 0 1px var(--arc-hairline);
}

.toggle {
    position: absolute;
    right: 22px;
    bottom: 22px;
    display: grid;
    place-items: center;
    width: 38px;
    height: 38px;
    border-radius: 999px;
    background: rgba(13, 15, 20, 0.62);
    -webkit-backdrop-filter: blur(8px);
    backdrop-filter: blur(8px);
    color: #fff;
    font-size: 18px;
    opacity: 0.85;
    transition: opacity 0.2s, transform 0.2s var(--arc-ease), background-color 0.2s;
}

.toggle:hover {
    opacity: 1;
    transform: scale(1.06);
    background: rgba(13, 15, 20, 0.8);
}

.toggle:focus-visible,
.action:focus-visible {
    outline: 2px solid var(--vp-c-brand-1);
    outline-offset: 3px;
}

.caption {
    max-width: 680px;
    margin: 28px auto 0;
    color: var(--vp-c-text-2);
    font-size: 15px;
    line-height: 1.7;
    text-wrap: pretty;
}

.caption a {
    color: var(--vp-c-brand-1);
    font-weight: 500;
    text-decoration: underline;
    text-decoration-color: color-mix(in srgb, currentColor 40%, transparent);
    text-underline-offset: 3px;
    transition: text-decoration-color 0.2s;
}

.caption a:hover {
    text-decoration-color: currentColor;
}

@media (min-width: 640px) {
    .hero {
        padding-left: 48px;
        padding-right: 48px;
        padding-top: calc(var(--vp-nav-height) + var(--vp-layout-top-height, 0px) + 80px);
    }

    .showcase {
        margin-top: 88px;
    }
}

@media (min-width: 960px) {
    .hero {
        padding-left: 64px;
        padding-right: 64px;
        padding-top: calc(var(--vp-nav-height) + var(--vp-layout-top-height, 0px) + 96px);
    }
}

@media (max-width: 639px) {
    .window {
        padding: 5px;
        border-radius: 16px;
    }

    .window video {
        border-radius: 11px;
    }

    .toggle {
        right: 12px;
        bottom: 12px;
        width: 32px;
        height: 32px;
        font-size: 15px;
    }

    .action {
        height: 44px;
        padding: 0 18px;
    }
}

/* everything that moves does so only for those who haven't asked for less motion */
@media (prefers-reduced-motion: no-preference) {
    .eyebrow,
    .headline,
    .tagline,
    .actions,
    .showcase {
        animation: rise 0.9s var(--arc-ease) both;
    }

    .headline { animation-delay: 0.06s; }
    .tagline { animation-delay: 0.14s; }
    .actions { animation-delay: 0.22s; }
    .showcase { animation-delay: 0.32s; }

    .mark::after {
        animation: draw 0.9s var(--arc-ease) 0.7s both;
    }

    /* the window leans back as it comes into view and stands up as it is scrolled to */
    @supports (animation-timeline: view()) {
        .window {
            animation: stand linear both;
            animation-timeline: view();
            animation-range: entry 0% entry 100%;
        }

        .glow {
            animation: kindle linear both;
            animation-timeline: view();
            animation-range: entry 0% entry 100%;
        }
    }
}

@keyframes rise {
    from {
        opacity: 0;
        transform: translateY(18px);
    }
}

@keyframes draw {
    from {
        transform: scaleX(0);
    }
}

@keyframes stand {
    from {
        transform: rotateX(24deg) scale(0.9);
    }
}

@keyframes kindle {
    from {
        opacity: 0;
    }
}
</style>
