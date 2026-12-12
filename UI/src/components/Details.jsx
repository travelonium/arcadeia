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
import { mapProvider } from '../maps';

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
 * The camera of its make and its model, of which the model usually starts with the make, as in
 * Canon EOS R5, which isn't to be repeated.
 */
function camera(make, model) {
    if (make && model && !model.toLowerCase().startsWith(make.toLowerCase())) return `${make} ${model}`;
    return model ?? make ?? null;
}

/**
 * The section of the location a photo or a video was taken at, of which the coordinates are
 * linked to a map. The city, the region and the country are the ones of the place nearest to it
 * the server names it after, of which any may be missing.
 */
function locationSection({ latitude, longitude, altitude, direction, city, region, country }) {
    const located = (latitude != null) && (longitude != null);
    return {
        title: "Location",
        coordinates: located ? { latitude, longitude } : null,
        rows: [
            ["City", (located && city) ? city : null],
            ["Region", (located && region) ? region : null],
            ["Country", (located && country) ? country : null],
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
            // when nothing else tells it, and said to be external. The name of a file is too long
            // for where a row is told, so such a row has all of the width, the name above the rest
            rows: subtitles.map((stream, index) => {
                const named = stream.title ?? language(stream.language);
                const said = join([
                    codec(stream.codec), stream.title ? language(stream.language) : null, stream.forced ? "Forced" : null,
                    stream.default ? "Default" : null, stream.file ? "External" : null,
                ]);
                if (named || !stream.file) return [named ?? `Track ${index + 1}`, said];
                return [stream.file, said, null, true];
            }),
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
 * How far the transcript of a video being made is, in percent, or null of one that isn't being
 * made or that has yet to say.
 */
export function transcriptProgress(transcript) {
    if ((transcript?.state !== "running") || !Number.isFinite(transcript.progress)) return null;
    return Math.min(Math.max(Math.round(transcript.progress), 0), 100);
}

/**
 * Where the transcript of the speech of a video is at, in a word or a few: being made, made and
 * in what language, or what came of making it when nothing did.
 */
export function transcriptLabel(transcript) {
    if (!transcript) return null;
    if (transcript.state === "running") {
        const progress = transcriptProgress(transcript);
        // the audio of the video is read first, and the model downloaded when it's not there
        return (progress === null) ? "Preparing…" : `Transcribing… ${progress}%`;
    }
    if (transcript.state === "queued") return "Waiting to be transcribed";
    if (transcript.outcome === "failed") return transcript.transcribed ? "Failed; the one before is kept" : "Failed";
    if (transcript.transcribed || (transcript.outcome === "transcribed")) return ["Transcribed", language(transcript.language)].filter(Boolean).join(" · ");
    if (transcript.outcome === "noSpeech") return "No speech found";
    if (transcript.outcome === "noAudio") return "No audio";
    return "None";
}

/**
 * The details of a file, the ones its card has no room for, beside the grid.
 */
export class Details extends Component {

    static displayName = Details.name;

    // how often a transcript being made is asked after, in milliseconds: the server tells when
    // where it's at changes, so it's seldom asked, in case of that being missed, and often only
    // without a connection to be told through
    static TRANSCRIPT_INTERVAL = 3000;
    static TRANSCRIPT_FALLBACK_INTERVAL = 30000;

    constructor(props) {
        super(props);
        // what the file says of itself, read of it when its details are shown, and of which file,
        // and where the transcript of the speech of a video is at, and of which video
        this.state = { metadata: null, metadataId: null, transcript: null, transcriptId: null };
    }

    componentDidMount() {
        this.mounted = true;
        this.listen(this.props.signalRConnection);
        this.load();
    }

    componentDidUpdate(previous) {
        if (previous.signalRConnection !== this.props.signalRConnection) this.listen(this.props.signalRConnection);
        if (previous.source?.id !== this.props.source?.id) this.load();
    }

    componentWillUnmount() {
        this.mounted = false;
        this.listen(null);
        clearTimeout(this.asking);
    }

    /**
     * Listens to the server telling of a video whose transcription has changed, through the
     * connection given, and no more through the one before.
     */
    listen(connection) {
        if (this.listening === connection) return;
        this.listening?.off?.("TranscriptionChanged", this.onTranscriptionChanged);
        this.listening = connection ?? null;
        this.listening?.on?.("TranscriptionChanged", this.onTranscriptionChanged);
    }

    /**
     * Asks where the transcript of the video shown is at when the server tells it has changed.
     */
    onTranscriptionChanged = (id) => {
        if (this.mounted && id && (id === this.props.source?.id) && (this.props.source.type === "Video")) this.ask(id);
    };

    /**
     * How long until a transcript being made is asked after again.
     */
    interval() {
        return (this.listening?.state === "Connected") ? Details.TRANSCRIPT_FALLBACK_INTERVAL : Details.TRANSCRIPT_INTERVAL;
    }

    /**
     * Reads what the file says of itself, of which a response is dropped when another file's
     * details are shown by the time it comes.
     */
    load() {
        const source = this.props.source;
        clearTimeout(this.asking);
        this.awaited = null;
        this.setState({ metadata: null, metadataId: null, transcript: null, transcriptId: null });
        if (!source?.id || ((source.type !== "Photo") && (source.type !== "Video"))) return;
        const id = source.id;
        if (source.type === "Video") this.ask(id);
        fetch("/api/library/metadata/" + encodeURIComponent(id))
            .then((response) => response.ok ? response.json() : null)
            .then((metadata) => {
                if (this.mounted && metadata && (this.props.source?.id === id)) {
                    this.setState({ metadata, metadataId: id });
                }
            })
            .catch(() => {});
    }

    /**
     * Asks where the transcript of the video is at, and again in a while for as long as one is
     * waiting or being made. What comes for a video no longer shown is dropped.
     */
    ask(id) {
        clearTimeout(this.asking);
        // what comes of an asking is dropped when it's asked again meanwhile, as when told of a
        // change, so that what's older never comes after what's newer
        const turn = this.turn = (this.turn ?? 0) + 1;
        const latest = (transcript) => (turn === this.turn) ? this.told(id, transcript) : undefined;
        return fetch("/api/library/transcript/" + encodeURIComponent(id))
            .then((response) => {
                // the video is no more, and nothing is shown of its transcript
                if (response.status === 404) return { gone: true };
                return response.ok ? response.json() : null;
            })
            .then(latest)
            .catch(() => latest(null));
    }

    /**
     * Takes where the transcript of the video is at: it's shown, asked again in a while when it's
     * yet to be made, and what came of the one asked for here is said once it's done.
     */
    told(id, transcript) {
        if (!this.mounted || (this.props.source?.id !== id)) return;
        if (transcript?.gone) {
            if (this.awaited === id) this.awaited = null;
            this.setState({ transcript: null, transcriptId: null });
            return;
        }
        if (!transcript) {
            // it couldn't be asked this once, as of a server restarting: one that was being made
            // is asked after again, rather than left as being made for ever
            const shown = (this.state?.transcriptId === id) ? this.state.transcript : null;
            clearTimeout(this.asking);
            if (shown && (shown.state !== "idle")) this.asking = setTimeout(() => this.ask(id), this.interval());
            return;
        }
        this.setState({ transcript, transcriptId: id });
        clearTimeout(this.asking);
        if (transcript.state !== "idle") {
            this.asking = setTimeout(() => this.ask(id), this.interval());
            return;
        }
        if (this.awaited !== id) return;
        this.awaited = null;
        const name = this.props.source.name;
        if (transcript.outcome === "noSpeech") toast.info(`No speech was found in ${name}.`);
        else if (transcript.outcome === "noAudio") toast.info(`${name} has no audio to transcribe.`);
        else if ((transcript.transcribed || (transcript.outcome === "transcribed")) && (transcript.outcome !== "failed")) toast.success(`Transcribed ${name}.`);
        else toast.error(`Unable to transcribe ${name}.`);
    }

    /**
     * Asks for the speech of the video to be transcribed, whether transcription is enabled or not.
     */
    transcribe() {
        const id = this.props.source?.id;
        if (!id) return;
        this.awaited = id;
        // where it was at when asked before this is no longer of use
        const turn = this.turn = (this.turn ?? 0) + 1;
        return fetch("/api/library/transcript/" + encodeURIComponent(id), { method: "POST" })
            .then((response) => response.json().catch(() => null).then((body) => {
                if (!response.ok) throw new Error(body?.detail ?? "");
                // unless it's been asked again since, as when told of it starting at once
                if (turn === this.turn) this.told(id, body);
            }))
            .catch((error) => {
                if (this.awaited === id) this.awaited = null;
                if (this.mounted && (this.props.source?.id === id)) toast.error(error.message || "Unable to ask for the video to be transcribed.");
            });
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
            // when a video was recorded, which only the video itself says: by the clock of the
            // camera, as it is, of one that says nothing of its time zone
            ["Recorded", date(metadata?.video?.recorded ?? metadata?.video?.recordedLocal)],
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
        // the map the location is opened on, which is the default one unless another is set
        const map = mapProvider(this.props.map);
        // a video of subtitles of its own isn't to be transcribed: those are shown and searched
        const transcript = ((this.state?.transcriptId === source.id) && this.state.transcript?.available) ? this.state.transcript : null;
        const transcribing = transcript && (transcript.state !== "idle");
        const progress = transcriptProgress(transcript);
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
                            <img src={"/api/thumbnails/" + (source.thumbnailsId ?? source.id) + "/large.jpg"} alt={source.name + " Preview"} />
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
                                            <a className="map" href={map.link(section.coordinates.latitude, section.coordinates.longitude)} target="_blank" rel="noopener noreferrer" aria-label={"Show on " + map.name} title={"Show on " + map.name}>
                                                <i className="bi bi-geo-alt"></i>
                                            </a>
                                        </> : <></>
                                    }
                                </div>
                                <dl className="details-rows">
                                    {
                                        section.rows.map(([label, value, time, wide], index) =>
                                            <div key={index} className={wide ? "wide" : undefined}>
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
                        transcript ?
                        <section className="details-transcript">
                            <div className="heading">
                                <span className="eyebrow">Transcript</span>
                                <button type="button" className="transcribe" disabled={!!transcribing} title="Transcribe the speech of this video" onClick={() => this.transcribe()}>
                                    <i className={transcribing ? "bi bi-hourglass-split" : "bi bi-mic"}></i>
                                    <span>{transcript.transcribed ? "Transcribe Again" : "Transcribe"}</span>
                                </button>
                            </div>
                            <dl className="details-rows">
                                <div>
                                    <dt>Status</dt>
                                    <dd>
                                        {transcriptLabel(transcript)}
                                        {
                                            (progress !== null) ?
                                            <span className="transcript-progress" role="progressbar" aria-label="Transcription progress" aria-valuemin={0} aria-valuemax={100} aria-valuenow={progress}>
                                                <span style={{ width: progress + "%" }}></span>
                                            </span> : null
                                        }
                                    </dd>
                                </div>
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
