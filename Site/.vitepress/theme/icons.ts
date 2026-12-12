/*
 *  Copyright © 2026 Travelonium AB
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

// The icons the home page draws, inlined as SVG so neither the icon font nor
// its stylesheet has to be downloaded. To use another Bootstrap icon in the
// front matter of index.md, import it here under its name.

import arrowUpRight from 'bootstrap-icons/icons/arrow-up-right.svg?raw'
import binoculars from 'bootstrap-icons/icons/binoculars.svg?raw'
import book from 'bootstrap-icons/icons/book.svg?raw'
import boxSeam from 'bootstrap-icons/icons/box-seam.svg?raw'
import cloudArrowUp from 'bootstrap-icons/icons/cloud-arrow-up.svg?raw'
import codeSlash from 'bootstrap-icons/icons/code-slash.svg?raw'
import collectionPlay from 'bootstrap-icons/icons/collection-play.svg?raw'
import files from 'bootstrap-icons/icons/files.svg?raw'
import geoAlt from 'bootstrap-icons/icons/geo-alt.svg?raw'
import github from 'bootstrap-icons/icons/github.svg?raw'
import hddNetwork from 'bootstrap-icons/icons/hdd-network.svg?raw'
import pauseFill from 'bootstrap-icons/icons/pause-fill.svg?raw'
import playCircle from 'bootstrap-icons/icons/play-circle.svg?raw'
import playFill from 'bootstrap-icons/icons/play-fill.svg?raw'
import search from 'bootstrap-icons/icons/search.svg?raw'

const icons: Record<string, string> = {
    'arrow-up-right': arrowUpRight,
    'binoculars': binoculars,
    'book': book,
    'box-seam': boxSeam,
    'cloud-arrow-up': cloudArrowUp,
    'code-slash': codeSlash,
    'collection-play': collectionPlay,
    'files': files,
    'geo-alt': geoAlt,
    'github': github,
    'hdd-network': hddNetwork,
    'pause-fill': pauseFill,
    'play-circle': playCircle,
    'play-fill': playFill,
    'search': search,
}

/** The markup of the icon of the given name, or nothing when it isn't one of the above. */
export function icon(name?: string): string {
    return (name && icons[name]) || ''
}

/** Whether the link leaves the site, and so opens in a tab of its own. */
export function external(link?: string): boolean {
    return /^https?:\/\//.test(link ?? '')
}
