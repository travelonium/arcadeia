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

import './NavMenu.css';
import cx from 'classnames';
import { Flag } from './toolbar/Flag';
import { connect } from "react-redux";
import { Button } from './toolbar/Button';
import Activity from './toolbar/Activity';
import React, { Component } from 'react';
import { flushSync } from 'react-dom';
import { extract, withRouter } from '../utils';
import { setTheme } from '../features/ui/slice';
import { HistoryDropdown } from './toolbar/HistoryDropdown';
import UserDropdown from './toolbar/UserDropdown';

class NavMenu extends Component {
    static displayName = NavMenu.name;

    constructor(props) {
        super(props);
        this.searchTimeout = null;
        this.searchInput = React.createRef();
        this.onKeyDown = this.onKeyDown.bind(this);
        this.state = {
            timeout: 0,
            query: this.query,
        };
    }

    get query() {
        return this.props.searchParams.get('query') ?? "";
    }

    componentDidMount() {
        document.addEventListener('keydown', this.onKeyDown);
    }

    componentWillUnmount() {
        document.removeEventListener('keydown', this.onKeyDown);
        clearTimeout(this.searchTimeout);
    }

    componentDidUpdate(prevProps) {
        // update the internal state with the latest query parameter value if anything has changed
        if (prevProps.location.search !== this.props.location.search) this.setState({
            query: this.query,
        });
    }

    updateSearchParams(replace = false) {
        this.props.setSearchParams((params) => {
            if (this.state.query) {
                params.set('query', this.state.query);
            } else {
                params.delete('query');
            }
            return params;
        }, { replace: replace });
    }

    /**
     * Focus the search when the slash key is pressed anywhere it wouldn't be typed into something.
     */
    onKeyDown(event) {
        if ((event.key !== '/') || event.metaKey || event.ctrlKey || event.altKey) return;
        const target = event.target;
        if (target?.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target?.tagName)) return;
        if (document.querySelector('.modal.show')) return;
        const input = this.searchInput.current;
        if (!input || input.disabled) return;
        event.preventDefault();
        input.focus();
        input.select();
    }

    onSearchKeyDown(event) {
        if (event.key === 'Escape') event.target.blur();
    }

    onSearchChange(event) {
        let value = event.target.value;
        if (this.searchTimeout != null) {
            clearTimeout(this.searchTimeout);
        }
        this.setState({
            query: value
        }, () => {
            this.searchTimeout = setTimeout(() => this.onSearchChangeTimeout(), this.state.timeout);
        });
    }

    onSearchChangeTimeout() {
        clearTimeout(this.searchTimeout);
        const replace = (this.props.searchParams.get('query') && this.state.query) ? true : false;
        this.updateSearchParams(replace);
    }

    onSearchClear(event) {
        event.preventDefault();
        clearTimeout(this.searchTimeout);
        this.setState({
            query: ""
        }, () => {
            this.updateSearchParams();
            this.searchInput.current?.focus();
        });
    }

    onToggleTheme(value, event) {
        const apply = () => this.props.dispatch(setTheme(value));
        const reduced = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
        if (!document.startViewTransition || reduced) {
            apply();
            return;
        }
        // reveal the new theme in a circle growing from the button, or its center when it wasn't clicked
        const rect = event?.currentTarget?.getBoundingClientRect?.();
        const x = event?.clientX || (rect ? rect.left + (rect.width / 2) : window.innerWidth);
        const y = event?.clientY || (rect ? rect.top + (rect.height / 2) : 0);
        const radius = Math.hypot(Math.max(x, window.innerWidth - x), Math.max(y, window.innerHeight - y));
        // the snapshot of the new theme is taken once the callback returns, so the update can't be left for later
        const transition = document.startViewTransition(() => flushSync(apply));
        transition.ready.then(() => {
            document.documentElement.animate({
                clipPath: [`circle(0px at ${x}px ${y}px)`, `circle(${radius}px at ${x}px ${y}px)`],
            }, {
                duration: 480,
                easing: 'cubic-bezier(0.2, 0.8, 0.2, 1)',
                pseudoElement: '::view-transition-new(root)',
            });
        }).catch(() => {});
    }

    onHistorySelect(source) {
        let fullPath = extract(null, source, "fullPath");
        if (fullPath) {
            this.props.library.current?.view(source);
        }
    }

    onBrandClick(event) {
        event.preventDefault();
        event.stopPropagation();
        const url = encodeURI("/" + this.props.location.search);
        this.props.navigate(url);
    }

    render() {
        const settings = encodeURI("/settings" + this.props.location.search);
        const disabled = this.props.location.pathname?.startsWith('/settings') ?? false;
        return (
            <header className="app-bar toolbar">
                <a className="brand" href="/" aria-label="Arcadeia" onClick={this.onBrandClick.bind(this)}>
                    <svg width="30" height="30" className="logo-emblem">
                        <use xmlnsXlink="http://www.w3.org/1999/xlink" xlinkHref="#logo-emblem"></use>
                    </svg>
                    <svg height="16" width="124" className="logo-text">
                        <use xmlnsXlink="http://www.w3.org/1999/xlink" xlinkHref="#logo-text"></use>
                    </svg>
                </a>
                <label className={cx("search", { disabled })}>
                    <i className="bi bi-search"></i>
                    <input ref={this.searchInput} value={this.state.query} onChange={this.onSearchChange.bind(this)} onKeyDown={this.onSearchKeyDown.bind(this)} type="text" placeholder="Search your library" aria-label="Search" autoComplete="off" spellCheck={false} disabled={disabled} />
                    {
                        (this.state.query) ?
                        <button type="button" className="clear" title="Clear" onClick={this.onSearchClear.bind(this)}><i className="bi bi-x-lg"></i></button> :
                        <kbd title="Press / to search">/</kbd>
                    }
                </label>
                <div className="actions">
                    <Activity library={this.props.library} available={!disabled} />
                    <HistoryDropdown name="history" tooltip="History" limit={this.props.ui.history.items} solr={this.props.settings?.Solr?.URL} onSelect={this.onHistorySelect.bind(this)} disabled={disabled} />
                    <Flag button name="theme" true={"dark"} false={"light"} tooltip={(this.props.ui.theme === "dark") ? "Switch to Light" : "Switch to Dark"} value={this.props.ui.theme} set="bi-moon-stars" unset="bi-sun" onChange={this.onToggleTheme.bind(this)} />
                    <Button name="settings" icon="bi-gear" tooltip="Settings" onClick={() => this.props.navigate(settings)} />
                    <UserDropdown />
                </div>
            </header>
        );
    }
}

const mapStateToProps = (state) => ({
    ui: {
        theme: state.ui.theme,
        history: {
            items: state.ui.history.items
        }
    },
    settings: state.settings.current
});

export default connect(mapStateToProps, null, null, { forwardRef: true })(
    withRouter(NavMenu)
);
