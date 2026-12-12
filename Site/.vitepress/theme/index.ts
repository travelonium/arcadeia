/*
 *  Copyright © 2024 Travelonium AB
 *
 *  This file is part of Arcadeia.
 *
 *  Arcadeia is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU Affero General Public License as published
 *  by the Free Software Foundation, either version 3 of the License, or
 *  (at your option) any later version.
 *
 *  Arcadeia is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of
 *  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 *  GNU Affero General Public License for more details.
 *
 *  You should have received a copy of the GNU Affero General Public License
 *  along with Arcadeia. If not, see <https://www.gnu.org/licenses/>.
 *
 */

// https://vitepress.dev/guide/custom-theme

import { h } from 'vue'
import type { Theme } from 'vitepress'
import DefaultTheme from 'vitepress/theme'
import HomeHero from './home-hero.vue'
import HomeFeatures from './home-features.vue'
import './style.css'

export default {
    extends: DefaultTheme,
    Layout: () => {
        // The home page tells its hero and its features under names of their own in
        // the front matter of index.md, so the ones of the default theme aren't drawn
        // and these take their places.
        // https://vitepress.dev/guide/extending-default-theme#layout-slots
        return h(DefaultTheme.Layout, null, {
            'home-hero-before': () => h(HomeHero),
            'home-features-before': () => h(HomeFeatures),
        })
    },
} satisfies Theme
