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

import cx from 'classnames';
import { Component } from 'react';
import { Flag } from './toolbar/Flag';
import { connect } from "react-redux";
import Card from 'react-bootstrap/Card';
import { Thumbnail } from './Thumbnail';
import { isEqual } from 'lodash';
import { hiding } from '../features/restrictions/slice';
import { selectIsAdmin, selectUser } from '../features/auth/slice';
import update from 'immutability-helper';
import Popover from 'react-bootstrap/Popover';
import { EditableText } from './EditableText';
import OverlayTrigger from 'react-bootstrap/OverlayTrigger';
import { duration, size, extract, clone, withRouter, isEqualExcluding, encodePath } from '../utils';

export class MediaContainer extends Component {

    static displayName = MediaContainer.name;
    static defaultProps = {
        view: "card"
    }

    constructor(props) {
        super(props);
        this.animateInterval = null;
        this.state = {
            current: clone(this.props.source),
            previous: clone(this.props.source),
        };
    }

    shouldComponentUpdate(nextProps, nextState) {
        const currentProps = this.props;
        const currentState = this.state;

        // check if significant differences exist in props or state, excluding specific keys
        const havePropsChanged = !isEqualExcluding(currentProps, nextProps, 'ref', 'forwardedRef', 'library', 'onOpen', 'onLocate', 'onView', 'onUpdate', 'onSelect', 'onDetails', 'onAccess');
        const hasStateChanged = !isEqualExcluding(currentState, nextState);

        // calculate the differences in state and props
        /*
        const updatedProps = differenceWith(currentProps, nextProps, 'ref', 'forwardedRef', 'library', 'onOpen', 'onView', 'onUpdate');
        const updatedState = differenceWith(currentState, nextState);
        */

        const shouldUpdate = havePropsChanged || hasStateChanged;

        /*
        if (shouldUpdate) console.group(`shouldComponentUpdate(${shouldUpdate})`); else console.groupCollapsed(`shouldComponentUpdate(${shouldUpdate})`);
        if (!isEmpty(updatedProps)) console.debug("Props: ", updatedProps);
        if (!isEmpty(updatedState)) console.debug("State: ", updatedState);
        console.groupEnd();
        */

        return shouldUpdate;
    }

    componentDidUpdate(prevProps) {
        // the grid keeps the containers mounted, so follow the item when the library hands over a different or an updated one
        if (!isEqual(prevProps.source, this.props.source)) {
            this.setState({
                current: clone(this.props.source),
                previous: clone(this.props.source),
            });
        }
    }

    set(source, callback = undefined) {
        this.setState(prevState => {
            return {
                current: update(prevState.current, {
                    $merge: source
                })
            }
        }, () => {
            callback?.(this.state.current);
        });
    }

    update(source, callback = undefined) {
        this.setState({
            current: source,
        }, () => {
            this.props.onUpdate(source, false, (source, succeeded) => {
                this.setState({
                    current: succeeded ? clone(source) : clone(this.state.previous),
                    previous: succeeded ? clone(this.state.current) : clone(this.state.previous),
                }, () => {
                    callback?.(this.state.current);
                });
            });
        });
    }

    toggle(flag) {
        let source = Object.assign({}, this.state.current);
        let flags = extract([], source, 'flags');
        let index = flags.indexOf(flag);
        if (index !== -1) {
            flags.splice(index, 1);
        } else {
            flags.push(flag);
        }
        source['flags'] = flags;
        this.update(source);
    }

    rename(name) {
        let source = Object.assign({}, this.state.current);
        source.name = name;
        this.update(source);
    }

    redescribe(description) {
        let source = Object.assign({}, this.state.current);
        source.description = description;
        this.update(source);
    }

    onClick(event) {
        let player = !(event.shiftKey || event.metaKey || (event.button === 1));
        if (this.state.current.type === "Folder") {
            this.props.onOpen(this.state.current, false);
        } else {
            this.props.onView(this.state.current, this.props.index, player);
        }
    }

    onAuxClick(event) {
        if ((this.state.current.type !== "Folder") && (event.button === 1)) {
            event.preventDefault();
            event.stopPropagation();
            this.props.onView(this.state.current, this.props.index, false);
        }
    }

    onToggleFavorite(value, event) {
        this.toggle("Favorite");
    }

    onDuplicates(event) {
        event.preventDefault();
        event.stopPropagation();
        const params = new URLSearchParams(this.props.location.search);
        params.set('duplicates', true);
        const source = this.state.current;
        const path = source.fullPath;
        const url = encodePath(path) + "?" + params.toString();
        this.props.navigate(url);
    }

    // list only the files that look like this one, among the files that are listed
    onSimilar(event) {
        event.preventDefault();
        event.stopPropagation();
        const params = new URLSearchParams(this.props.location.search);
        params.delete('duplicates');
        params.set('similar', true);
        params.set('like', this.state.current.id);
        this.props.navigate(this.props.location.pathname + "?" + params.toString());
    }

    // open the folder the item is located in, instead of the item itself
    onLocation(event) {
        event.preventDefault();
        event.stopPropagation();
        this.props.onLocate?.(this.state.current.path);
    }

    /**
     * Where the item is located, for the listings gathering the files of several folders. The folder
     * it's in is always shown and it's the ones above it that give way when there's no room, as the
     * files of a group mostly share where their paths begin.
     */
    location(source) {
        const path = source?.path;
        if (!this.props.located || !path) return <></>;
        const folders = path.split('/').filter((folder) => folder);
        const folder = folders.pop() ?? "Library";
        const above = folders.length ? (folders.join('/') + '/') : "";
        return (
            <div className="location" role="button" title={"Open " + path} onClick={this.onLocation.bind(this)}>
                <i className="bi bi-folder2"></i>
                {above ? <span className="above">{above}</span> : <></>}
                <span className="folder">{folder}</span>
            </div>
        );
    }

    onAccess(event) {
        // choosing whom it's hidden from doesn't open the item
        event.preventDefault();
        event.stopPropagation();
        this.props.onAccess?.(this.state.current);
    }

    onDetails(event) {
        // showing the details doesn't open the item
        event.preventDefault();
        event.stopPropagation();
        this.props.onDetails?.(this.state.current);
    }

    onOrigin(event) {
        // the URL opens on its own, not the item as well
        event.preventDefault();
        event.stopPropagation();
        const url = this.state.current?.url;
        if (url) window.open(url, "_blank", "noopener,noreferrer");
    }

    /**
     * The site a file was downloaded from, opening the URL it was downloaded from. It's a button
     * rather than a link as the whole item is one already, and a link can't be in another. Only a
     * web address is opened, as anything else isn't one to be opened from a page.
     */
    origin(source) {
        const url = source?.url;
        if (!url) return <></>;
        let address = null;
        try {
            address = new URL(url);
        } catch {
            return <span className="origin" title={url}><i className="bi bi-link-45deg"></i>{url}</span>;
        }
        const host = address.hostname.replace(/^www\./, "") || url;
        if ((address.protocol !== "http:") && (address.protocol !== "https:")) {
            return <span className="origin" title={url}><i className="bi bi-link-45deg"></i>{host}</span>;
        }
        return (
            <span className="origin">
                <button type="button" className="link" title={"Open " + url} onClick={this.onOrigin.bind(this)} onAuxClick={this.onOrigin.bind(this)}><i className="bi bi-link-45deg"></i>{host}</button>
            </span>
        );
    }

    onEditing(editing) {
        this.props.library.current.editing = editing;
    }

    preview(props) {
        let name = extract(0, this.state.current, 'name');
        let width = extract(0, this.state.current, 'width');
        let height = extract(0, this.state.current, 'height');
        if (!height || !width || (this.state.current.type !== "Photo")) return <div></div>;
        let src = "/api/thumbnails/" + (this.props.source.thumbnailsId ?? this.props.source.id) + "/large.jpg";
        return (
            <Popover {...props} id="popover-preview" className="photo-preview" >
                <Popover.Body>
                    <img src={src} alt={name + ' Preview'} />
                </Popover.Body>
            </Popover>
        );
    }

    onSelect(event) {
        // selecting never opens the item, whichever keys are held
        event.preventDefault();
        event.stopPropagation();
        this.props.onSelect?.(this.state.current, this.props.index, event.shiftKey);
    }

    /**
     * The tile every view is made of: the thumbnail with what's known about the item laid over
     * it, and the name with the details which each view places and trims in the stylesheet.
     */
    tile(source) {
        const flags = source?.flags ?? [];
        const favorite = flags.includes('Favorite');
        const selected = this.props.selected ?? false;
        const media = (source.type === "Video") || (source.type === "Audio") || (source.type === "Photo");
        const children = (source?.children ?? [])
            .filter((item) => ((item.type === "Audio") || (item.type === "Photo") || (item.type === "Video")) && item.thumbnails > 0)
            .map((item) => item.thumbnailsId ?? item.id)
            .slice()
            .reverse();
        return (
            <Card className={cx((children.length > 0) ? "" : "childless")} onClick={this.onClick.bind(this)} onAuxClick={this.onAuxClick.bind(this)} >
                <OverlayTrigger placement="auto" delay={{ show: 1000, hide: 0 }} overlay={this.preview.bind(this)}>
                    <div className="thumbnail-container">
                        <Thumbnail key={source.id + ":" + source.thumbnails + ":" + (source.thumbnailsId ?? "")} source={source} children={children} library={this.props.library} />
                        <div className="properties">
                        {
                            (source.type === "Folder") ? <i className="type bi bi-folder-fill"></i> :
                            (source.extension) ? <span className="property extension" title="Extension">{source.extension}</span> : <></>
                        }
                        {
                            (source.duplicates > 0) ?
                            <span className="property duplicates" role="button" title="Show the duplicates" onClick={this.onDuplicates.bind(this)}><i className="bi bi-files"></i>{source.duplicates}</span> :
                            <></>
                        }
                        {
                            (source.similar > 0) ?
                            <span className="property similar" role="button" title={(source.type === "Video") ? "Show the videos that look like this one" : "Show the photos that look like this one"} onClick={this.onSimilar.bind(this)}><i className="bi bi-images"></i>{source.similar}</span> :
                            <></>
                        }
                        {
                            source.blurred ?
                            <span className="property blurred" title="Less sharp than another photo that looks like this one"><i className="bi bi-droplet-half"></i></span> :
                            <></>
                        }
                            <span className="spacer"></span>
                        {
                            (source.width && source.height) ?
                            <span className="property resolution" title="Resolution">{`${source.width} × ${source.height}`}</span> :
                            <></>
                        }
                        {
                            (source.duration > 0) ?
                            <span className="property duration" title="Duration">{duration(source.duration)}</span> :
                            <></>
                        }
                        </div>
                        <div className="flags">
                            <span className="select" role="checkbox" aria-checked={selected} aria-label="Select" title={selected ? "Deselect" : "Select, hold Shift to select a range"} onClick={this.onSelect.bind(this)}>
                                <i className={cx("bi", selected ? "bi-check-circle-fill" : "bi-circle")}></i>
                            </span>
                            <span className="spacer"></span>
                            <Flag name="favorite" tooltip={(favorite ? "Unflag" : "Flag") + " Favorite"} value={favorite} set="bi-star-fill" unset="bi-star" onChange={this.onToggleFavorite.bind(this)} />
                            {
                                // an admin's alone, where there are users to hide it from
                                this.props.admin ?
                                <button type="button" className={cx("details", "access", { "set": this.props.restricted })} aria-label="Choose whom it's hidden from" title={this.props.restricted ? "Hidden from some users" : "Hide from users"} onClick={this.onAccess.bind(this)}>
                                    <i className={cx("bi", this.props.restricted ? "bi-shield-lock-fill" : "bi-shield-lock")}></i>
                                </button> : <></>
                            }
                            {
                                (source.type !== "Folder") ?
                                <button type="button" className={cx("details", { "open": this.props.detailed })} aria-label={this.props.detailed ? "Hide the details" : "Show the details"} aria-pressed={this.props.detailed ?? false} title={this.props.detailed ? "Hide the details" : "Details"} onClick={this.onDetails.bind(this)}>
                                    <i className={cx("bi", this.props.detailed ? "bi-info-circle-fill" : "bi-info-circle")}></i>
                                </button> : <></>
                            }
                        </div>
                    </div>
                </OverlayTrigger>
                <div className="content-container">
                    <EditableText name="Name" className="name text-overflow-ellipsis" row={1} value={source.name} onEditing={this.onEditing.bind(this)} onChange={this.rename.bind(this)} />
                    {this.location(source)}
                    <div className="meta">
                        {(source.size) ? <span>{size(source.size)}</span> : <></>}
                        {(source.width && source.height) ? <span>{`${source.width} × ${source.height}`}</span> : <></>}
                        {(media && (source.views > 0)) ? <span>{source.views + ((source.views === 1) ? " view" : " views")}</span> : <></>}
                        {this.origin(source)}
                    </div>
                    <EditableText name="Description" className="description text-overflow-ellipsis" row={1} value={source.description} onEditing={this.onEditing.bind(this)} onChange={this.redescribe.bind(this)} />
                </div>
            </Card>
        );
    }

    render() {
        const source = this.state.current;
        const view = this.props.view.toLowerCase();
        const type = extract(null, source, 'type');
        let href = source.fullPath;
        switch (type) {
            case "Photo":
                href = "/api/preview/photo/" + source.id + "/" + source.name;
                break;
            case "Video":
                href = "/api/preview/video/" + source.id + "/" + source.name;
                break;
            default:
                break
        }
        return (
            <a href={href} className={cx("media-container" + (source.type ? (" " + source.type.toLowerCase()) : ""), (view.toLowerCase() + "-view"), {"selected": this.props.selected, "located": this.props.located})} onClick={(event) => event.preventDefault()} >
            {
                this.tile(source)
            }
            </a>
        );
    }
}

const mapStateToProps = (state, props) => {
    // the admins of an instance with users are the ones who hide things from them
    const admin = selectIsAdmin(state) && !!selectUser(state);
    return {
        admin,
        restricted: admin && (hiding(state.restrictions?.list, props.source?.fullPath).length > 0),
    };
};

export default connect(mapStateToProps, null, null, { forwardRef: true })(
    withRouter(MediaContainer)
);
