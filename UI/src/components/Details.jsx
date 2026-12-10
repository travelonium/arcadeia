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

import { Component } from 'react';
import { toast } from 'react-toastify';
import { duration, size } from '../utils';

/**
 * A date as it's read in the details, or nothing when there's none.
 */
export function date(value) {
    if (!value) return null;
    const parsed = new Date(value);
    if (isNaN(parsed)) return null;
    return parsed.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
}

/**
 * Whether a URL is a web address, the only kind that's made a link to be opened from a page.
 */
export function web(url) {
    try {
        const address = new URL(url);
        return (address.protocol === "http:") || (address.protocol === "https:");
    } catch {
        return false;
    }
}

/**
 * The details of a file, the ones its card has no room for, beside the grid.
 */
export class Details extends Component {

    static displayName = Details.name;

    copy(text, what) {
        if (!navigator.clipboard) {
            toast.error(`Unable to copy the ${what}.`);
            return;
        }
        navigator.clipboard.writeText(text)
            .then(() => toast.success(`Copied the ${what}.`))
            .catch(() => toast.error(`Unable to copy the ${what}.`));
    }

    /**
     * The rows of what's known of the file, leaving out what isn't.
     */
    rows(source) {
        const type = [source.type, source.extension?.toUpperCase(), source.contentType].filter(Boolean).join(" · ");
        return [
            ["Size", (source.size > 0) ? `${size(source.size)} (${source.size.toLocaleString()} bytes)` : null],
            ["Type", type || null],
            ["Resolution", (source.width && source.height) ? `${source.width} × ${source.height}` : null],
            ["Duration", (source.duration > 0) ? duration(source.duration) : null],
            ["Views", (source.views > 0) ? String(source.views) : null],
        ].filter(([, value]) => value !== null);
    }

    dates(source) {
        return [
            ["Taken", date(source.dateTaken)],
            ["Added", date(source.dateAdded)],
            ["Created", date(source.dateCreated)],
            ["Modified", date(source.dateModified)],
            ["Last viewed", date(source.dateAccessed)],
        ].filter(([, value]) => value !== null);
    }

    copyButton(text, what) {
        return (
            <button type="button" className="copy" aria-label={`Copy the ${what}`} title="Copy" onClick={() => this.copy(text, what)}>
                <i className="bi bi-copy"></i>
            </button>
        );
    }

    render() {
        const source = this.props.source;
        if (!source) return <></>;
        const rows = this.rows(source);
        const dates = this.dates(source);
        const path = source.path;
        return (
            <aside className="details-panel" aria-label="Details">
                <div className="details-header">
                    <div className="details-title">
                        <div className="eyebrow">Details</div>
                        <h2>{source.name}</h2>
                    </div>
                    <button type="button" className="close-details" aria-label="Close the details" title="Close" onClick={() => this.props.onClose?.()}>
                        <i className="bi bi-x-lg"></i>
                    </button>
                </div>
                <div className="details-body">
                    {
                        (source.thumbnails > 0) ?
                        <div className="details-preview">
                            <img src={"/api/thumbnails/" + source.id + "/large.jpg"} alt={source.name + " Preview"} />
                            {(source.duration > 0) ? <span className="property">{duration(source.duration)}</span> : <></>}
                        </div> : <></>
                    }
                    <dl className="details-rows">
                        {
                            path ?
                            <div>
                                <dt>Location</dt>
                                <dd className="location-row">
                                    <button type="button" className="link" title={"Open " + path} onClick={() => this.props.onLocate?.(path)}>{path}</button>
                                    {this.copyButton(source.fullPath ?? path, "path")}
                                </dd>
                            </div> : <></>
                        }
                        {rows.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
                    </dl>
                    {
                        source.url ?
                        <section className="details-origin">
                            <div className="heading">
                                <i className="bi bi-link-45deg"></i>
                                <span>Downloaded from</span>
                                {this.copyButton(source.url, "URL")}
                            </div>
                            {web(source.url) ? <a href={source.url} target="_blank" rel="noopener noreferrer">{source.url}</a> : <span>{source.url}</span>}
                        </section> : <></>
                    }
                    {
                        (dates.length > 0) ?
                        <section>
                            <div className="eyebrow">Dates</div>
                            <dl className="details-rows">
                                {dates.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
                            </dl>
                        </section> : <></>
                    }
                    {
                        source.checksum ?
                        <section>
                            <div className="heading">
                                <span className="eyebrow">Checksum</span>
                                {this.copyButton(source.checksum, "checksum")}
                            </div>
                            <code className="checksum">{source.checksum}</code>
                        </section> : <></>
                    }
                </div>
            </aside>
        );
    }
}

export default Details;
