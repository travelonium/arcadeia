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
 * A number rounded to as many decimals as given at most, without the zeros at its end.
 */
function round(value, decimals = 1) {
    return String(Number(value.toFixed(decimals)));
}

/**
 * How long a photo was exposed for, as a fraction of a second when it's shorter than one.
 */
export function exposure(seconds) {
    if (!(seconds > 0)) return null;
    if (seconds >= 1) return `${round(seconds)} s`;
    return `1/${Math.round(1 / seconds)} s`;
}

/**
 * A coordinate in degrees, on the side of the equator or of the meridian it's on.
 */
export function coordinate(degrees, positive, negative) {
    return `${Math.abs(degrees).toFixed(5)}° ${(degrees < 0) ? negative : positive}`;
}

/**
 * The link to a location on a map, opened from the page.
 */
export function map(latitude, longitude) {
    return `https://www.openstreetmap.org/?mlat=${latitude}&mlon=${longitude}#map=16/${latitude}/${longitude}`;
}

/**
 * The camera of its make and its model, of which the model usually starts with the make, as in
 * Canon EOS R5, which isn't to be repeated.
 */
function camera(make, model) {
    if (make && model && !model.toLowerCase().startsWith(make.toLowerCase())) return `${make} ${model}`;
    return model ?? make ?? null;
}

/**
 * The section of the location a photo or a video was taken at, of which the coordinates are
 * linked to a map.
 */
function locationSection({ latitude, longitude, altitude, direction }) {
    const located = (latitude != null) && (longitude != null);
    return {
        title: "Location",
        coordinates: located ? { latitude, longitude } : null,
        rows: [
            ["Coordinates", located ? `${coordinate(latitude, "N", "S")}, ${coordinate(longitude, "E", "W")}` : null],
            ["Altitude", (located && (altitude != null)) ? `${Math.round(altitude)} m` : null],
            ["Direction", (located && (direction != null)) ? `${Math.round(direction)}°` : null],
        ],
    };
}

/**
 * The sections leaving out the rows of what isn't known and the sections nothing is known of.
 */
function known(sections) {
    return sections
        .map((section) => ({ ...section, rows: section.rows.filter(([, value]) => (value !== null) && (value !== undefined)) }))
        .filter((section) => section.rows.length > 0);
}

/**
 * The sections of what a photo says of itself, of the camera to the authoring, leaving out the
 * rows of what it doesn't say and the sections it says nothing of.
 */
export function photoSections(photo) {
    if (!photo) return [];

    const sign = (value) => (value > 0) ? `+${round(value)}` : round(value);

    return known([
        {
            title: "Camera",
            rows: [
                ["Camera", camera(photo.make, photo.model)],
                ["Lens", photo.lens ?? null],
                ["Software", photo.software ?? null],
                // the offset from UTC of the clock of the camera, which is wherever it was set
                ["Time zone", photo.timeZone ? `UTC${photo.timeZone}` : null],
            ],
        },
        {
            title: "Exposure",
            rows: [
                ["Aperture", (photo.aperture > 0) ? `ƒ/${round(photo.aperture)}` : null],
                ["Shutter", exposure(photo.exposureTime)],
                ["ISO", (photo.iso > 0) ? String(photo.iso) : null],
                ["Focal length", (photo.focalLength > 0) ?
                    `${round(photo.focalLength)} mm` + ((photo.focalLength35mm > 0) ? ` (${photo.focalLength35mm} mm in 35 mm)` : "") : null],
                ["Exposure bias", (photo.exposureBias != null) ? `${sign(photo.exposureBias)} EV` : null],
                ["Program", photo.exposureProgram ?? null],
                ["Metering", photo.meteringMode ?? null],
                ["White balance", photo.whiteBalance ?? null],
                ["Flash", (photo.flash != null) ? (photo.flash ? "Fired" : "Did not fire") : null],
            ],
        },
        locationSection(photo),
        {
            title: "Image",
            rows: [
                // a photo of a color profile of its own is said to be of an uncalibrated color space
                ["Color space", ((photo.colorSpace === "Uncalibrated") && photo.colorProfile) ? null : (photo.colorSpace ?? null)],
                ["Color profile", photo.colorProfile ?? null],
                ["Bit depth", (photo.bitDepth > 0) ? `${photo.bitDepth}-bit` : null],
            ],
        },
        {
            title: "Authoring",
            rows: [
                ["Caption", photo.caption ?? null],
                ["Keywords", (photo.keywords?.length > 0) ? photo.keywords.join(", ") : null],
                ["Artist", photo.artist ?? null],
                ["Copyright", photo.copyright ?? null],
            ],
        },
    ]);
}

// the names the codecs ffprobe tells of are known by
const codecs = {
    h264: "H.264", hevc: "HEVC", av1: "AV1", vp9: "VP9", vp8: "VP8", mpeg4: "MPEG-4", mpeg2video: "MPEG-2", mpeg1video: "MPEG-1",
    prores: "ProRes", dnxhd: "DNxHD", mjpeg: "Motion JPEG", theora: "Theora", wmv3: "WMV 9", vc1: "VC-1",
    aac: "AAC", ac3: "AC-3", eac3: "E-AC-3", truehd: "TrueHD", dts: "DTS", opus: "Opus", vorbis: "Vorbis", mp3: "MP3", mp2: "MP2",
    flac: "FLAC", alac: "ALAC", wmav2: "WMA",
    subrip: "SRT", ass: "ASS", ssa: "SSA", webvtt: "WebVTT", mov_text: "Timed text", hdmv_pgs_subtitle: "PGS", dvd_subtitle: "VobSub",
    dvb_subtitle: "DVB", eia_608: "CEA-608",
};

/**
 * The name a codec is known by, of the name ffprobe tells it by.
 */
export function codec(name) {
    if (!name) return null;
    if (name.startsWith("pcm_")) return "PCM";
    return codecs[name] ?? name.toUpperCase();
}

/**
 * A bitrate in kilobits or in megabits a second.
 */
export function bitrate(bits) {
    if (!(bits > 0)) return null;
    if (bits >= 1000000) return `${round(bits / 1000000)} Mb/s`;
    return `${Math.round(bits / 1000)} kb/s`;
}

/**
 * The name of a language of the code ffprobe tells it by, such as eng, or the code when it has none.
 */
export function language(code) {
    if (!code) return null;
    try {
        return new Intl.DisplayNames(["en"], { type: "language" }).of(code) ?? code;
    } catch {
        return code;
    }
}

/**
 * The channels of an audio track, as stereo or 5.1 rather than as their count.
 */
export function channels(track) {
    const layout = track.channelLayout?.replace(/\(.*\)$/, "");
    if (layout === "mono") return "Mono";
    if (layout === "stereo") return "Stereo";
    if (layout && /^\d/.test(layout)) return layout;
    if (track.channels === 1) return "Mono";
    if (track.channels === 2) return "Stereo";
    return (track.channels > 0) ? `${track.channels} channels` : null;
}

/**
 * The sections of what ffprobe says of a video, of its streams, its chapters, the phone it was
 * taken with and its container, leaving out what it doesn't say.
 */
export function videoSections(video) {
    if (!video) return [];

    const streams = video.video ?? [];
    const audio = video.audio ?? [];
    const subtitles = video.subtitles ?? [];
    const chapters = video.chapters ?? [];
    // a track is told by its title, or by its language, or by its number when it has neither
    const track = (stream, index) => stream.title ?? language(stream.language) ?? `Track ${index + 1}`;
    const join = (parts) => parts.filter(Boolean).join(" · ") || null;

    return known([
        ...streams.map((stream, index) => ({
            title: (streams.length > 1) ? `Video ${index + 1}` : "Video",
            rows: [
                ["Codec", join([codec(stream.codec), stream.profile])],
                ["Resolution", (streams.length > 1) && stream.width && stream.height ? `${stream.width} × ${stream.height}` : null],
                ["Frame rate", (stream.frameRate > 0) ? `${round(stream.frameRate, 2)} fps` : null],
                ["Bitrate", bitrate(stream.bitrate)],
                ["Color", join([(stream.bitDepth > 0) ? `${stream.bitDepth}-bit` : null, stream.chroma])],
                ["HDR", stream.hdr ?? null],
                ["Rotation", stream.rotation ? `${stream.rotation}° clockwise` : null],
            ],
        })),
        {
            title: "Audio",
            rows: audio.map((stream, index) => [
                track(stream, index),
                join([
                    codec(stream.codec), channels(stream), (stream.sampleRate > 0) ? `${round(stream.sampleRate / 1000)} kHz` : null,
                    bitrate(stream.bitrate), stream.title ? language(stream.language) : null, ((audio.length > 1) && stream.default) ? "Default" : null,
                ]),
            ]),
        },
        {
            title: "Subtitles",
            // a subtitle of a file of its own, beside the video, is told by the name of the file
            // when nothing else tells it, and said to be external
            rows: subtitles.map((stream, index) => [
                stream.title ?? language(stream.language) ?? stream.file ?? `Track ${index + 1}`,
                join([
                    codec(stream.codec), stream.title ? language(stream.language) : null, stream.forced ? "Forced" : null,
                    stream.default ? "Default" : null, stream.file ? "External" : null,
                ]),
            ]),
        },
        {
            title: "Chapters",
            // the start of a chapter, in seconds, is what the video is played from when it's chosen
            rows: chapters.map((chapter, index) => [duration(chapter.start), chapter.title ?? `Chapter ${index + 1}`, chapter.start]),
        },
        {
            title: "Camera",
            rows: [
                ["Camera", camera(video.make, video.model)],
                ["Software", video.software ?? null],
            ],
        },
        locationSection(video),
        {
            title: "Container",
            rows: [
                ["Format", video.format ?? null],
                ["Bitrate", bitrate(video.bitrate)],
                ["Timecode", video.timecode ?? null],
                ["Encoder", video.encoder ?? null],
            ],
        },
    ]);
}

/**
 * The details of a file, the ones its card has no room for, beside the grid.
 */
export class Details extends Component {

    static displayName = Details.name;

    constructor(props) {
        super(props);
        // what the file says of itself, read of it when its details are shown, and of which file
        this.state = { metadata: null, metadataId: null };
    }

    componentDidMount() {
        this.mounted = true;
        this.load();
    }

    componentDidUpdate(previous) {
        if (previous.source?.id !== this.props.source?.id) this.load();
    }

    componentWillUnmount() {
        this.mounted = false;
    }

    /**
     * Reads what the file says of itself, of which a response is dropped when another file's
     * details are shown by the time it comes.
     */
    load() {
        const source = this.props.source;
        this.setState({ metadata: null, metadataId: null });
        if (!source?.id || ((source.type !== "Photo") && (source.type !== "Video"))) return;
        const id = source.id;
        fetch("/api/library/metadata/" + encodeURIComponent(id))
            .then((response) => response.ok ? response.json() : null)
            .then((metadata) => {
                if (this.mounted && metadata && (this.props.source?.id === id)) {
                    this.setState({ metadata, metadataId: id });
                }
            })
            .catch(() => {});
    }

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

    dates(source, metadata) {
        return [
            ["Taken", date(source.dateTaken)],
            // when a video was recorded, which only the video itself says
            ["Recorded", date(metadata?.video?.recorded)],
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
        const metadata = (this.state?.metadataId === source.id) ? this.state.metadata : null;
        const dates = this.dates(source, metadata);
        const path = source.path;
        const sections = [...photoSections(metadata?.photo), ...videoSections(metadata?.video)];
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
                        sections.map((section) =>
                            <section key={section.title} className={"details-" + section.title.toLowerCase().replace(/\s+/g, "-")}>
                                <div className="heading">
                                    <span className="eyebrow">{section.title}</span>
                                    {
                                        section.coordinates ?
                                        <>
                                            {this.copyButton(`${section.coordinates.latitude}, ${section.coordinates.longitude}`, "coordinates")}
                                            <a className="map" href={map(section.coordinates.latitude, section.coordinates.longitude)} target="_blank" rel="noopener noreferrer" aria-label="Show on a map" title="Show on a map">
                                                <i className="bi bi-geo-alt"></i>
                                            </a>
                                        </> : <></>
                                    }
                                </div>
                                <dl className="details-rows">
                                    {
                                        section.rows.map(([label, value, time], index) =>
                                            <div key={index}>
                                                <dt>{label}</dt>
                                                <dd>
                                                    {
                                                        ((time != null) && this.props.onSeek) ?
                                                        <button type="button" className="link" title={`Play from ${label}`} onClick={() => this.props.onSeek(source, time)}>{value}</button> :
                                                        value
                                                    }
                                                </dd>
                                            </div>
                                        )
                                    }
                                </dl>
                            </section>
                        )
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
