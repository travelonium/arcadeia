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
import { useData } from 'vitepress'
import { external, icon } from './icons'

// the cards are told in the front matter of index.md
const { frontmatter } = useData()

// the colors of the logo, taken in turn by the cards
const tones = ['blue', 'red', 'yellow', 'green']

// tells the card under the pointer where it is, for the light that follows it
function light(event: PointerEvent) {
    const card = (event.target as HTMLElement).closest<HTMLElement>('.card')
    if (!card) return
    const bounds = card.getBoundingClientRect()
    card.style.setProperty('--x', `${event.clientX - bounds.left}px`)
    card.style.setProperty('--y', `${event.clientY - bounds.top}px`)
}
</script>

<template>
    <section v-if="frontmatter.highlights" class="features" aria-label="Features">
        <div class="grid" @pointermove="light">
            <article
                v-for="(feature, index) in frontmatter.highlights"
                :key="feature.title"
                class="card"
                :class="[feature.size, tones[index % tones.length], { linked: feature.link }]"
            >
                <span class="chip" aria-hidden="true" v-html="icon(feature.icon)"></span>
                <div class="words">
                    <h2 class="title">
                        <a
                            v-if="feature.link"
                            :href="feature.link"
                            :target="external(feature.link) ? '_blank' : undefined"
                            :rel="external(feature.link) ? 'noopener noreferrer' : undefined"
                        >{{ feature.title }}</a>
                        <template v-else>{{ feature.title }}</template>
                    </h2>
                    <p class="details">{{ feature.details }}</p>
                </div>
                <span v-if="feature.link" class="go" aria-hidden="true" v-html="icon('arrow-up-right')"></span>
                <span v-if="feature.size" class="watermark" aria-hidden="true" v-html="icon(feature.icon)"></span>
            </article>
        </div>
    </section>
</template>

<style scoped>
.features {
    padding: 0 24px;
    margin-top: 96px;
}

.grid {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
    gap: 16px;
    max-width: 1152px;
    margin: 0 auto;
}

.card {
    --tone: var(--arc-blue);
    --ink: var(--arc-blue-ink);
    position: relative;
    display: flex;
    flex-direction: column;
    gap: 22px;
    padding: 28px;
    border: 1px solid var(--arc-hairline);
    border-radius: 22px;
    background: var(--arc-surface);
    box-shadow: var(--arc-shadow-sm);
    overflow: hidden;
    isolation: isolate;
    transition: transform 0.35s var(--arc-ease), box-shadow 0.35s var(--arc-ease), border-color 0.35s;
}

.card.red {
    --tone: var(--arc-red);
    --ink: var(--arc-red-ink);
}

.card.yellow {
    --tone: var(--arc-yellow);
    --ink: var(--arc-yellow-ink);
}

.card.green {
    --tone: var(--arc-green);
    --ink: var(--arc-green-ink);
}

/* a light in the color of the card that follows the pointer over it */
.card::before {
    content: '';
    position: absolute;
    z-index: -1;
    inset: 0;
    border-radius: inherit;
    background: radial-gradient(420px circle at var(--x, 50%) var(--y, 0%), color-mix(in srgb, var(--tone) 15%, transparent), transparent 62%);
    opacity: 0;
    transition: opacity 0.35s;
    pointer-events: none;
}

.card:hover {
    border-color: color-mix(in srgb, var(--tone) 38%, var(--arc-hairline));
    box-shadow: var(--arc-shadow-md);
}

.card:hover::before {
    opacity: 1;
}

.card.linked:hover {
    transform: translateY(-3px);
}

.chip {
    position: relative;
    display: grid;
    flex: none;
    place-items: center;
    width: 46px;
    height: 46px;
    border-radius: 14px;
    background: color-mix(in srgb, var(--tone) 14%, transparent);
    box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--tone) 22%, transparent);
    color: var(--ink);
    font-size: 21px;
}

.chip :deep(svg),
.go :deep(svg),
.watermark :deep(svg) {
    display: block;
    width: 1em;
    height: 1em;
}

.title {
    margin: 0;
    color: var(--vp-c-text-1);
    font-size: 17px;
    font-weight: 600;
    line-height: 1.35;
    letter-spacing: -0.015em;
}

.title a {
    color: inherit;
    text-decoration: none;
}

/* the link of a title is stretched over its card, so all of the card leads where it does */
.title a::after {
    content: '';
    position: absolute;
    inset: 0;
}

.title a:focus-visible {
    outline: none;
}

.card:has(.title a:focus-visible) {
    outline: 2px solid var(--vp-c-brand-1);
    outline-offset: 3px;
}

.details {
    margin: 8px 0 0;
    color: var(--vp-c-text-2);
    font-size: 15px;
    line-height: 1.65;
    text-wrap: pretty;
}

.go {
    position: absolute;
    top: 26px;
    right: 26px;
    color: var(--vp-c-text-3);
    font-size: 15px;
    transition: color 0.25s, transform 0.35s var(--arc-ease);
    pointer-events: none;
}

.card:hover .go {
    color: var(--ink);
    transform: translate(2px, -2px);
}

/* the icon of a larger card, drawn large and faint in the room that it has to spare */
.watermark {
    display: none;
    position: absolute;
    z-index: -1;
    right: -28px;
    bottom: -44px;
    color: var(--tone);
    font-size: 210px;
    opacity: 0.07;
    transform: rotate(-12deg);
    pointer-events: none;
}

@media (min-width: 640px) {
    .features {
        padding: 0 48px;
        margin-top: 120px;
    }

    .grid {
        grid-template-columns: repeat(2, minmax(0, 1fr));
    }

    .card.wide {
        grid-column: 1 / -1;
    }
}

@media (min-width: 960px) {
    .features {
        padding: 0 64px;
    }

    /* two cards to the first row, three to the next ones, and one across the last */
    .grid {
        grid-template-columns: repeat(6, minmax(0, 1fr));
        gap: 20px;
    }

    .card {
        grid-column: span 2;
    }

    .card.large {
        grid-column: span 3;
        min-height: 260px;
        gap: 52px;
        padding: 34px;
    }

    .card.large .title {
        font-size: 24px;
        letter-spacing: -0.025em;
    }

    .card.large .details {
        max-width: 28em;
        font-size: 16px;
    }

    .card.large .go {
        top: 34px;
        right: 34px;
    }

    .watermark {
        display: block;
    }

    .card.wide {
        flex-direction: row;
        align-items: center;
        gap: 24px;
        padding: 30px 34px;
    }

    .card.wide .details {
        margin-top: 4px;
    }

    .card.wide .go {
        position: static;
        margin-left: auto;
        font-size: 18px;
    }

    .card.wide .watermark {
        right: 110px;
        bottom: -70px;
    }
}

/* the cards rise into place as they are scrolled to, where the browser can tell that they are */
@media (prefers-reduced-motion: no-preference) {
    @supports (animation-timeline: view()) {
        .card {
            animation: surface linear both;
            animation-timeline: view();
            animation-range: entry 0% entry 70%;
        }
    }
}

@keyframes surface {
    from {
        opacity: 0;
        translate: 0 28px;
    }
}
</style>
