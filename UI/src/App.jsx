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

import { withRouter } from './utils';
import { connect } from "react-redux";
import { toast } from 'react-toastify';
import React, { Component } from 'react';
import NavMenu from './components/NavMenu';
import Library from './components/Library';
import Settings from './components/Settings';
import { Route, Routes } from 'react-router';
import { setTheme } from './features/ui/slice';
import { reportJob } from './features/activity/slice';
import { sample, estimate } from './features/activity/estimate';
import { readSettings } from './features/settings/slice';
import { MessagePackHubProtocol } from '@microsoft/signalr-protocol-msgpack';
import { HubConnectionBuilder, HttpTransportType, LogLevel } from '@microsoft/signalr';

export class App extends Component {
    static displayName = App.name;

    constructor(props) {
        super(props);
        this.signalRConnection = null;
        this.library = React.createRef();
        // when the progress of each job of the server was last reported to the activity panel
        this.reported = {};
        // how far each job of the server was at the times it was reported, which its speed is told of
        this.samples = {};
        // initialize the theme setting it to dark/light mode
        this.onSelectMode();
    }

    componentDidMount() {
        // read the settings
        this.props.dispatch(readSettings());
        // update the mode dynamically based on the user’s system color scheme preference (light or dark)
        window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', e => this.onSelectMode(e.matches ? 'dark' : 'light'));
        // create the signalR connection and setup notifications
        this.setupSignalRConnection(this.setupNotifications.bind(this));
    }

    componentWillUnmount() {
        window.matchMedia('(prefers-color-scheme: dark)').removeEventListener('change', e => this.onSelectMode(this, e.matches ? 'dark' : 'light'));
        // the connection is of the user who was signed in, and isn't kept for another
        this.signalRConnection?.stop?.()?.catch?.(() => {});
        this.signalRConnection = null;
    }

    onSelectMode(mode) {
        if (!mode) mode = window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
        this.props.dispatch(setTheme(mode));
    }

    setupNotifications(connection) {
        connection.on("Refresh", (path) => {
            this.library?.current?.refresh();
        });
        connection.on("ShowScanProgress", (uuid, title, path, item, index, total) => {
            this.reportProgress('scan', uuid, title, item, index, total, path);
        });
        connection.on("ScanCancelled", (uuid, title, path) => {
            this.reportCancelled('scan', uuid, title);
        });
        connection.on("ShowUpdateProgress", (uuid, title, item, index, total) => {
            this.reportProgress('update', uuid, title, item, index, total);
        });
        connection.on("UpdateCancelled", (uuid, title) => {
            this.reportCancelled('update', uuid, title);
        });
    }

    setupSignalRConnection(callback = undefined) {
        if (this.signalRConnection) return;
        const connection = new HubConnectionBuilder()
                               .withUrl("/signalr", { transport: HttpTransportType.WebSockets })
                               .withAutomaticReconnect()
                               .withHubProtocol(new MessagePackHubProtocol())
                               .configureLogging(LogLevel.Information)
                               .build();
        this.signalRConnection = connection;
        connection.start()
        .then(() => {
            callback?.(connection);
        })
        .catch(error => console.error("Error while starting a SignalR connection: ", error));
    }

    /**
     * Report the progress of a job of the server to the activity panel.
     */
    reportProgress(kind, uuid, title, item, index, total, path = null) {
        if ([uuid, title, index, total].some(value => value == null)) return;
        const now = Date.now();
        const interval = 250; // the throttling interval in ms
        const finished = (index + 1) >= total;
        // the progress is reported for every single item, which is far more often than it's worth rendering
        if (!finished && (uuid in this.reported) && (now - this.reported[uuid] < interval)) return;
        this.reported[uuid] = now;
        this.samples[uuid] = sample(this.samples[uuid], now, index);
        const estimated = finished ? null : estimate(this.samples[uuid], total);
        this.props.dispatch(reportJob({
            id: uuid,
            kind: kind,
            title: title,
            // once finished, what was gone through instead of the last item of it
            detail: finished ? [path, `${total} ${(total === 1) ? "item" : "items"}`].filter(Boolean).join(" · ") : item,
            progress: (total > 0) ? Math.min(1, (index + 1) / total) : null,
            rate: estimated?.rate ?? null,
            eta: estimated?.eta ?? null,
            state: finished ? 'succeeded' : 'active',
        }));
        if (finished) {
            delete this.reported[uuid];
            delete this.samples[uuid];
        }
    }

    reportCancelled(kind, uuid, title) {
        if ([uuid, title].some(value => value == null)) return;
        delete this.reported[uuid];
        delete this.samples[uuid];
        this.props.dispatch(reportJob({
            id: uuid,
            kind: kind,
            title: title,
            detail: null,
            rate: null,
            eta: null,
            state: 'cancelled',
        }));
        toast.warn(title);
    }

    render() {
        return (
            <>
                <NavMenu library={this.library} />
                <Routes>
                    <Route path="/settings/*" element={<Settings />} />
                    <Route exact path='/*' element={<Library ref={this.library} forwardedRef={this.library} signalRConnection={this.signalRConnection} />} />
                </Routes>
            </>
        );
    }
}

const mapStateToProps = (state) => ({
    ui: {
        theme: state.ui.theme,
    }
});

export default connect(mapStateToProps, null, null)(withRouter(App));

