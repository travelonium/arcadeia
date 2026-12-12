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

import Card from 'react-bootstrap/Card';
import { toast } from 'react-toastify';
import { useSelector } from 'react-redux';
import { selectIsAdmin } from '../../features/auth/slice';
import { useState, useEffect, useRef, useCallback } from 'react';
import { Container, Row, Col, ListGroup, Spinner, Badge, Button } from 'react-bootstrap';

const LICENSES = {
    "CC-BY-4.0": "https://creativecommons.org/licenses/by/4.0/",
    "ImageMagick": "https://imagemagick.org/license/",
    "Public Domain": "https://sqlite.org/copyright.html",
    "Build-dependent": "https://ffmpeg.org/legal.html",
};

// The tools and the server libraries are of the versions the server tells, by their names, and the
// web interface libraries of the versions of their packages, which are known as it's built.
const THIRD_PARTY = [
    {
        title: "Bundled Tools",
        items: [
            { name: "FFmpeg", url: "https://ffmpeg.org", license: "Build-dependent" },
            { name: "whisper.cpp", url: "https://github.com/ggml-org/whisper.cpp", license: "MIT" },
            { name: "Whisper Models", url: "https://github.com/openai/whisper", license: "MIT" },
            { name: "yt-dlp", url: "https://github.com/yt-dlp/yt-dlp", license: "Unlicense" },
            { name: "GeoNames", url: "https://www.geonames.org", license: "CC-BY-4.0" },
            { name: "Apache Solr", url: "https://solr.apache.org", license: "Apache-2.0" },
            { name: "Apache HTTP Server", url: "https://httpd.apache.org", license: "Apache-2.0" },
        ],
    },
    {
        title: "Server Libraries",
        items: [
            { name: ".NET & ASP.NET Core", url: "https://dotnet.microsoft.com", license: "MIT" },
            { name: "SolrNet", url: "https://github.com/SolrNet/SolrNet", license: "Apache-2.0" },
            { name: "Magick.NET", url: "https://github.com/dlemstra/Magick.NET", license: "Apache-2.0" },
            { name: "ImageMagick", url: "https://imagemagick.org", license: "ImageMagick" },
            { name: "Microsoft.Data.Sqlite", url: "https://github.com/dotnet/efcore", license: "MIT" },
            { name: "SQLite", url: "https://sqlite.org", license: "Public Domain" },
            { name: "MessagePack for C#", url: "https://github.com/MessagePack-CSharp/MessagePack-CSharp", license: "MIT" },
        ],
    },
    {
        title: "Web Interface Libraries",
        items: [
            { name: "React", package: "react", url: "https://react.dev", license: "MIT" },
            { name: "React Bootstrap", package: "react-bootstrap", url: "https://react-bootstrap.github.io", license: "MIT" },
            { name: "Bootstrap", package: "bootstrap", url: "https://getbootstrap.com", license: "MIT" },
            { name: "Bootstrap Icons", package: "bootstrap-icons", url: "https://icons.getbootstrap.com", license: "MIT" },
            { name: "Bootswatch", url: "https://bootswatch.com", license: "MIT" },
            { name: "Redux Toolkit", package: "@reduxjs/toolkit", url: "https://redux-toolkit.js.org", license: "MIT" },
            { name: "React Redux", package: "react-redux", url: "https://github.com/reduxjs/react-redux", license: "MIT" },
            { name: "Redux Persist", package: "redux-persist", url: "https://github.com/rt2zz/redux-persist", license: "MIT" },
            { name: "React Router", package: "react-router", url: "https://reactrouter.com", license: "MIT" },
            { name: "React Toastify", package: "react-toastify", url: "https://github.com/fkhadra/react-toastify", license: "MIT" },
            { name: "React Window", package: "react-window", url: "https://github.com/bvaughn/react-window", license: "MIT" },
            { name: "React SortableJS", package: "react-sortablejs", url: "https://github.com/SortableJS/react-sortablejs", license: "MIT" },
            { name: "Video.js", package: "@videojs/react", url: "https://videojs.com", license: "Apache-2.0" },
            { name: "hls.js", package: "hls.js", url: "https://github.com/video-dev/hls.js", license: "Apache-2.0" },
            { name: "Viewer.js", package: "viewerjs", url: "https://fengyuanchen.github.io/viewerjs", license: "MIT" },
            { name: "SignalR", package: "@microsoft/signalr", url: "https://github.com/dotnet/aspnetcore/tree/main/src/SignalR", license: "MIT" },
            { name: "Axios", package: "axios", url: "https://axios-http.com", license: "MIT" },
            { name: "Lodash", package: "lodash", url: "https://lodash.com", license: "MIT" },
            { name: "Animate.css", package: "animate.css", url: "https://animate.style", license: "MIT" },
            { name: "Classnames", package: "classnames", url: "https://github.com/JedWatson/classnames", license: "MIT" },
            { name: "Immutability Helper", package: "immutability-helper", url: "https://github.com/kolodny/immutability-helper", license: "MIT" },
            { name: "path-browserify", package: "path-browserify", url: "https://github.com/browserify/path-browserify", license: "MIT" },
        ],
    },
];

function licenseUrl(license) {
    return LICENSES[license] ?? `https://spdx.org/licenses/${license}.html`;
}

function Link({ href, children }) {
    if (!href) return children;
    return <a href={href} target="_blank" rel="noopener noreferrer">{children}</a>;
}

function Item({ label, children }) {
    return (
        <ListGroup.Item className="d-flex align-items-center px-0">
            <span className="text-muted text-nowrap me-3">{label}</span>
            <span className="ms-auto text-end text-break">{children}</span>
        </ListGroup.Item>
    );
}

function Loading() {
    return (
        <div className="d-flex justify-content-center my-2">
            <Spinner animation="border" size="sm" />
        </div>
    );
}

export default function About() {
    // a component is updated by an admin alone, which everyone is on a public instance
    const admin = useSelector(selectIsAdmin);
    const [about, setAbout] = useState(null);
    const [updates, setUpdates] = useState({});
    const unmounted = useRef(false);
    const updating = useRef({});

    const loadAbout = useCallback(() => {
        return fetch("/api/about", {
            method: "GET",
            headers: {
                accept: "application/json",
            }
        })
        .then((response) => {
            if (!response.ok) throw new Error(`Failed to retrieve the application information: ${response.statusText}`);
            return response.json();
        })
        .then((result) => {
            if (!unmounted.current) setAbout(result);
        })
        .catch((error) => {
            console.error(error);
            toast.error(error.message);
        });
    }, []);

    // the newer versions are looked for elsewhere, so the rest is shown without them when they can't be
    const loadUpdates = useCallback(() => {
        return fetch("/api/about/updates", {
            method: "GET",
            headers: {
                accept: "application/json",
            }
        })
        .then((response) => {
            if (!response.ok) throw new Error(`Failed to look for updates: ${response.statusText}`);
            return response.json();
        })
        .then((result) => {
            if (unmounted.current) return;
            // an update that's over is told of, and the versions are asked for again as one has changed
            Object.entries(result).forEach(([name, update]) => {
                if (!updating.current[name] || update.updating) return;
                if (update.error) toast.error(`Failed to update ${name}: ${update.error}`);
                else toast.success(`${name} has been updated.`);
                loadAbout();
            });
            updating.current = Object.fromEntries(Object.entries(result).map(([name, update]) => [name, update.updating]));
            setUpdates(result);
        })
        .catch((error) => {
            console.error(error);
        });
    }, [loadAbout]);

    // read the application information and look for updates once on mount
    useEffect(() => {
        unmounted.current = false;
        loadAbout();
        loadUpdates();
        return () => {
            unmounted.current = true;
        };
    }, [loadAbout, loadUpdates]);

    // follow an update while there's one
    useEffect(() => {
        if (!Object.values(updates).some((update) => update.updating)) return;
        const timer = setTimeout(loadUpdates, 1000);
        return () => clearTimeout(timer);
    }, [updates, loadUpdates]);

    const onUpdate = useCallback((name) => {
        updating.current = { ...updating.current, [name]: true };
        setUpdates((value) => ({ ...value, [name]: { ...value[name], updating: true, progress: null, error: null } }));
        fetch(`/api/about/updates/${encodeURIComponent(name)}`, {
            method: "POST",
            headers: {
                accept: "application/json",
            }
        })
        .then(async (response) => {
            if (response.ok) return;
            const result = await response.json().catch(() => null);
            throw new Error(result?.message ?? `Failed to update ${name}: ${response.statusText}`);
        })
        .catch((error) => {
            console.error(error);
            toast.error(error.message);
            // it hasn't started, so there's no end of it to tell of
            updating.current = { ...updating.current, [name]: false };
            loadUpdates();
        });
    }, [loadUpdates]);

    // The newer version there is of a component, with a button that updates it when it can be updated from
    // here, or how far its update is while it's being updated.
    const renderUpdate = (name) => {
        const update = updates[name];
        if (update?.updating) {
            return (
                <span className="d-flex align-items-center text-muted me-3">
                    {/* as tall as the text beside it, which the size of the spinners of the application at large isn't */}
                    <Spinner animation="border" className="flex-shrink-0 me-2" style={{ width: "1em", height: "1em" }} />
                    Updating{update.progress ? ` ${Math.round(update.progress * 100)}%` : "…"}
                </span>
            );
        }
        if (!update?.available) return null;
        return (
            <span className="d-flex align-items-center me-3">
                <Badge bg="info" className="me-2" title={update.updatable ? null : "It isn't updated from here. A newer version comes with a newer image or installation."}>
                    {update.latest} available
                </Badge>
                {
                    update.updatable && admin && (
                        <Button className="shadow-none" variant="outline-info" size="sm" onClick={() => onUpdate(name)}>
                            Update
                        </Button>
                    )
                }
            </span>
        );
    };

    const repository = about?.repository;
    const version = about?.version;
    const commit = about?.commit;
    // a version with a pre-release suffix is a build in between the releases
    const release = version && !version.includes('-');
    const commitDate = about?.commitDate ? new Date(about.commitDate).toLocaleDateString(undefined, { dateStyle: "long" }) : null;
    const source = repository && commit ? `${repository}/tree/${commit}` : repository;
    const versions = { ...about?.components, ...about?.libraries };

    return (
        <Container className="about">
            <Row className="align-items-center mb-2">
                <Col className="my-1">
                    <h2>About</h2>
                </Col>
            </Row>
            <Row>
                <Col>
                    <Container>

                        <Row className="logo align-items-center mb-3">
                            <Col className="d-flex flex-column align-items-center py-3">
                                <svg width="96" height="96" className="animate__animated animate__rotateIn mb-3">
                                    <use xmlnsXlink="http://www.w3.org/1999/xlink" xlinkHref="#logo-emblem"></use>
                                </svg>
                                <svg width="280" height="36">
                                    <use xmlnsXlink="http://www.w3.org/1999/xlink" xlinkHref="#logo-text"></use>
                                </svg>
                                <div className="mt-3">
                                    {
                                        about ? (
                                            <Badge bg="secondary">
                                                {version ? `Version ${version}` : "Unknown Version"}
                                            </Badge>
                                        ) : (
                                            <Spinner animation="border" size="sm" />
                                        )
                                    }
                                </div>
                            </Col>
                        </Row>

                        <Row className="version align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Version</b></Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body className="py-1">
                                    {!about && <Loading />}
                                    <ListGroup variant="flush" hidden={!about}>
                                        <Item label="Version">
                                            <Link href={release && repository ? `${repository}/releases/tag/${version}` : null}>{version ?? "Unknown"}</Link>
                                        </Item>
                                        <Item label="Commit">
                                            {commit ? <Link href={repository ? `${repository}/commit/${commit}` : null}><code>{commit.substring(0, 7)}</code></Link> : "Unknown"}
                                        </Item>
                                        <Item label="Commit Date">{commitDate ?? "Unknown"}</Item>
                                        <Item label="Runtime">{about?.runtime}</Item>
                                        <Item label="Operating System">{about?.operatingSystem} ({about?.architecture})</Item>
                                    </ListGroup>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="components align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Components</b></Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body className="py-1">
                                    {!about && <Loading />}
                                    <ListGroup variant="flush">
                                        {
                                            Object.entries(about?.components ?? {}).map(([name, componentVersion]) => (
                                                <Item key={name} label={name}>
                                                    {/* a row of its own, so that the spinner, the badge, the button and the version are centered on one line */}
                                                    <span className="d-flex flex-wrap align-items-center justify-content-end">
                                                        {renderUpdate(name)}
                                                        <span className={componentVersion ? null : "text-muted"}>{componentVersion ?? "Not Available"}</span>
                                                    </span>
                                                </Item>
                                            ))
                                        }
                                    </ListGroup>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="license align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>License &amp; Legal</b></Col>
                                        <Col xs="auto">
                                            <Badge bg="info">{about?.license ?? "AGPL-3.0-or-later"}</Badge>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    {about?.copyright && <Card.Text>{about.copyright}</Card.Text>}
                                    <Card.Text>
                                        Arcadeia is free software: you can redistribute it and/or modify it under the terms of the GNU Affero
                                        General Public License as published by the Free Software Foundation, either version 3 of the License,
                                        or (at your option) any later version.
                                    </Card.Text>
                                    <Card.Text>
                                        Arcadeia is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the
                                        implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU Affero General
                                        Public License for more details.
                                    </Card.Text>
                                    <Card.Text className="d-flex flex-wrap gap-3">
                                        <Link href={source}>Source Code</Link>
                                        <Link href="https://www.arcadeia.org/docs/legal.html">License &amp; Legal Guide</Link>
                                        <Link href="https://www.gnu.org/licenses/agpl-3.0.html">GNU Affero General Public License</Link>
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="legal align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header><b>Media Rights and Privacy</b></Card.Header>
                                <Card.Body>
                                    <Card.Text>Arcadeia’s license covers its software, not your media. Import and share only content you have permission to use, and preserve any required creator credits.</Card.Text>
                                    <Card.Text>Speech recognition runs locally. Missing models are downloaded from Hugging Face; URL imports contact the media source. Opening this page asks GitHub and Docker Hub for the latest versions of yt-dlp, whisper.cpp and FFmpeg, and an update is downloaded from them. Configuration can contain mount credentials and logs can contain media paths.</Card.Text>
                                    <Card.Text>Arcadeia has no built-in user authentication. Protect the application and its supporting services before exposing a deployment. Read-only settings do not provide authentication.</Card.Text>
                                    <Card.Text>Third-party components retain their own licenses. FFmpeg licensing depends on its build; yt-dlp dependencies and bundled executables can have additional terms. Review the legal guide and the licenses of the exact versions you redistribute.</Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        {
                            THIRD_PARTY.map((group) => (
                                <Row key={group.title} className="third-party align-items-center mb-3">
                                    <Card className="px-0">
                                        <Card.Header className="pe-2">
                                            <Row className="align-items-center">
                                                <Col><b>{group.title}</b></Col>
                                            </Row>
                                        </Card.Header>
                                        <Card.Body className="py-1">
                                            <ListGroup variant="flush">
                                                {
                                                    group.items.map((item) => (
                                                        <ListGroup.Item key={item.name} className="d-flex align-items-center px-0">
                                                            <Link href={item.url}>{item.name}</Link>
                                                            <span className="text-muted ms-2">{item.package ? __PACKAGE_VERSIONS__[item.package] : versions[item.name]}</span>
                                                            <span className="ms-auto">
                                                                <Link href={licenseUrl(item.license)}><Badge bg="secondary">{item.license}</Badge></Link>
                                                            </span>
                                                        </ListGroup.Item>
                                                    ))
                                                }
                                            </ListGroup>
                                        </Card.Body>
                                    </Card>
                                </Row>
                            ))
                        }

                    </Container>
                </Col>
            </Row>
        </Container>
    );
};
