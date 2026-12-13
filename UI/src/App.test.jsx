// @vitest-environment jsdom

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

import React from 'react';
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest';
import { toast } from 'react-toastify';
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router';
import { store } from './store';
import App, { App as AppComponent } from './App';

vi.mock('react-toastify', async (original) => ({
    ...(await original()),
    toast: { warn: vi.fn(), info: vi.fn(), success: vi.fn(), error: vi.fn(), dismiss: vi.fn() },
}));

// the mocks of what's constructed are functions, as an arrow function can't be
vi.mock('@microsoft/signalr', () => ({
    HubConnectionBuilder: vi.fn().mockImplementation(function () { return {
        withUrl: vi.fn().mockReturnThis(),
        withHubProtocol: vi.fn().mockReturnThis(),
        configureLogging: vi.fn().mockReturnThis(),
        withAutomaticReconnect: vi.fn().mockReturnThis(),
        build: vi.fn().mockReturnValue({
            start: vi.fn().mockResolvedValue(undefined),
            on: vi.fn(),
            off: vi.fn(),
            stop: vi.fn().mockResolvedValue(undefined),
        }),
    }; }),
    HttpTransportType: { WebSockets: 1 },
    LogLevel: { Information: 1 },
}));

vi.mock('@microsoft/signalr-protocol-msgpack', () => ({
    MessagePackHubProtocol: vi.fn().mockImplementation(function () { return {}; }),
}));

// jsdom does not implement matchMedia
Object.defineProperty(window, 'matchMedia', {
    writable: true,
    value: (query) => ({
        matches: false,
        media: query,
        onchange: null,
        addEventListener: () => {},
        removeEventListener: () => {},
        dispatchEvent: () => {},
    }),
});

it('renders without crashing', async () => {
    const div = document.createElement('div');
    document.body.appendChild(div);
    const root = createRoot(div);
    await act(async () => {
        root.render(
            <Provider store={store}>
                <MemoryRouter>
                    <App />
                </MemoryRouter>
            </Provider>
        );
        // let the async updates triggered by mounting (e.g. fetches and dropdown positioning) settle
        await new Promise((resolve) => setTimeout(resolve, 0));
    });
    act(() => root.unmount());
    document.body.removeChild(div);
});

// ─── the jobs of the server ───────────────────────────────────────────────────

describe('reporting the jobs of the server', () => {
    function makeInstance() {
        const instance = new AppComponent({ dispatch: vi.fn(), ui: { theme: 'light' } });
        instance.props.dispatch.mockClear();
        return instance;
    }

    const jobs = (instance) => instance.props.dispatch.mock.calls.map(([action]) => action).filter(action => action.type === 'activity/reportJob').map(action => action.payload);

    beforeEach(() => {
        vi.useFakeTimers();
        vi.mocked(toast.warn).mockClear();
    });

    afterEach(() => {
        vi.useRealTimers();
    });

    it('reports the first item, holds back the ones right after it and reports again later', () => {
        const instance = makeInstance();
        instance.reportProgress('scan', 'id', 'Scanning', '/a/1.mp4', 0, 10, '/a/');
        instance.reportProgress('scan', 'id', 'Scanning', '/a/2.mp4', 1, 10, '/a/');
        instance.reportProgress('scan', 'id', 'Scanning', '/a/3.mp4', 2, 10, '/a/');
        expect(jobs(instance)).toHaveLength(1);
        expect(jobs(instance)[0]).toMatchObject({ id: 'id', kind: 'scan', title: 'Scanning', detail: '/a/1.mp4', progress: 0.1, state: 'active' });
        vi.advanceTimersByTime(300);
        instance.reportProgress('scan', 'id', 'Scanning', '/a/4.mp4', 3, 10, '/a/');
        expect(jobs(instance)).toHaveLength(2);
        expect(jobs(instance)[1]).toMatchObject({ detail: '/a/4.mp4', progress: 0.4 });
    });

    it('always reports the last item, which finishes the job', () => {
        const instance = makeInstance();
        instance.reportProgress('scan', 'id', 'Scanning', '/a/1.mp4', 0, 2, '/a/');
        instance.reportProgress('scan', 'id', 'Scanning', '/a/2.mp4', 1, 2, '/a/');
        expect(jobs(instance)).toHaveLength(2);
        expect(jobs(instance)[1]).toMatchObject({ state: 'succeeded', progress: 1, detail: '/a/ · 2 items' });
    });

    it('tells the speed and the time left once the job has been followed for a while', () => {
        const instance = makeInstance();
        instance.reportProgress('scan', 'id', 'Scanning', '/a/1.mp4', 0, 1001, '/a/');
        expect(jobs(instance)[0]).toMatchObject({ rate: null, eta: null });
        vi.advanceTimersByTime(2000);
        instance.reportProgress('scan', 'id', 'Scanning', '/a/2.mp4', 20, 1001, '/a/');
        expect(jobs(instance)[1]).toMatchObject({ rate: null, eta: null });
        vi.advanceTimersByTime(8000);
        instance.reportProgress('scan', 'id', 'Scanning', '/a/3.mp4', 100, 1001, '/a/');
        expect(jobs(instance)[2]).toMatchObject({ rate: 10, eta: 90 });
        vi.advanceTimersByTime(1000);
        instance.reportProgress('scan', 'id', 'Scanning', '/a/4.mp4', 1000, 1001, '/a/');
        expect(jobs(instance)[3]).toMatchObject({ state: 'succeeded', rate: null, eta: null });
        expect(instance.samples).toEqual({});
    });

    it('forgets what it knew of a job that is cancelled', () => {
        const instance = makeInstance();
        instance.reportProgress('scan', 'id', 'Scanning', '/a/1.mp4', 0, 10);
        instance.reportCancelled('scan', 'id', 'Scanning Cancelled');
        expect(instance.samples).toEqual({});
        expect(jobs(instance).at(-1)).toMatchObject({ rate: null, eta: null });
    });

    it('throttles each job on its own', () => {
        const instance = makeInstance();
        instance.reportProgress('scan', 'one', 'Scanning', '/a/1.mp4', 0, 10);
        instance.reportProgress('update', 'two', 'Updating', '/a/1.mp4', 0, 10);
        expect(jobs(instance).map(job => job.id)).toEqual(['one', 'two']);
    });

    it('ignores a report that is missing what identifies the job or how far it is', () => {
        const instance = makeInstance();
        instance.reportProgress('scan', null, 'Scanning', '/a/1.mp4', 0, 10);
        instance.reportProgress('scan', 'id', 'Scanning', '/a/1.mp4', null, 10);
        instance.reportCancelled('scan', 'id', null);
        expect(jobs(instance)).toEqual([]);
        expect(toast.warn).not.toHaveBeenCalled();
    });

    it('marks the job as cancelled and says so', () => {
        const instance = makeInstance();
        instance.reportProgress('scan', 'id', 'Scanning', '/a/1.mp4', 0, 10);
        instance.reportCancelled('scan', 'id', 'Scanning Cancelled');
        expect(jobs(instance).at(-1)).toMatchObject({ id: 'id', state: 'cancelled', title: 'Scanning Cancelled' });
        expect(toast.warn).toHaveBeenCalledWith('Scanning Cancelled');
    });
});
