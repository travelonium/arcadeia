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
import { toast } from 'react-toastify';
import { useState, useEffect, useRef } from 'react';
import { Button } from './Button';
import { ViewDropdown } from './ViewDropdown';
import { SortDropdown } from './SortDropdown';
import { FilterDropdown } from './FilterDropdown';
import Form from 'react-bootstrap/Form';
import Dropdown from 'react-bootstrap/Dropdown';
import { getFlag, setFlag } from '../../utils';
import { useDispatch, useSelector } from 'react-redux';
import { useLocation, useSearchParams } from 'react-router';
import { setView, resetView, setSimilarSensitivity } from '../../features/ui/slice';
import { selectSimilarSensitivity } from '../../features/ui/selectors';
import { SENSITIVITIES, SENSITIVITY } from '../../similar';
import { setSort, resetSort } from '../../features/search/slice';

// what the Select menu offers, the predicates are handed to the library as they are
const selections = [
    { key: "all", label: "All", icon: "bi-check2-all", predicate: () => true },
    { key: "none", label: "None", icon: "bi-x-lg", predicate: () => false },
    { key: "videos", label: "Videos", icon: "bi-film", predicate: (item) => item.type === 'Video' },
    { key: "photos", label: "Photos", icon: "bi-image", predicate: (item) => item.type === 'Photo' },
    { key: "duplicates", label: "Duplicates", icon: "bi-files", predicate: 'duplicates' },
];

// what the scanner does with the folder being shown alone, as its settings do with all of the library
const scans = [
    { key: "scan", label: "Scan", icon: "bi-search", title: "Find the new and the changed files of this folder and its subfolders" },
    { key: "update", label: "Update", icon: "bi-arrow-repeat", title: "Revisit what's indexed of this folder and its subfolders and remove the entries of the files no longer there" },
];

function Chip({ icon, label, title, active, onClick }) {
    return (
        <button type="button" className={cx("chip", { active })} title={title} aria-pressed={active} onClick={onClick}>
            <i className={cx("bi", icon)} />
            <span>{label}</span>
        </button>
    );
}

/**
 * The slider of the levels of how alike the files have to look, from the strictest to the loosest.
 * It tells of every level it's moved over and, apart from those, of the one it's let go of at.
 */
function SensitivityRange({ value, onInput, onChange }) {
    const range = useRef(null);

    // the slider being let go of, or moved by a key, is told by the change event of the browser,
    // which isn't the one React goes by as that one comes with every step of the way
    useEffect(() => {
        const input = range.current;
        const onCommit = () => onChange(Number(input.value));
        input.addEventListener('change', onCommit);
        return () => input.removeEventListener('change', onCommit);
    }, [onChange]);

    return (
        <div className="sensitivity-range px-3 pb-2">
            <Form.Range ref={range} min={1} max={SENSITIVITIES.length} step={1} aria-label="Sensitivity" aria-valuetext={`Level ${value} of ${SENSITIVITIES.length}`}
                value={value} onChange={(event) => onInput(Number(event.target.value))} />
            <div className="ends d-flex justify-content-between" aria-hidden="true"><span>Strict</span><span>Loose</span></div>
        </div>
    );
}

/**
 * The menu setting how alike the files have to look to be listed together. The level is shown as
 * the slider is moved and only set once it's let go of, as the files are grouped again whenever
 * it's set.
 */
function SensitivityDropdown({ value, onChange }) {
    const [level, setLevel] = useState(value);

    useEffect(() => setLevel(value), [value]);

    return (
        <Dropdown className="sensitivity-menu d-inline" autoClose="outside">
            <Dropdown.Toggle as="button" type="button" id="dropdown-sensitivity" className="chip" title={`How alike the files have to look to be listed together, from 1, the strictest, to ${SENSITIVITIES.length}, the loosest. Default: ${SENSITIVITY}.`}>
                <i className="bi bi-sliders" />
                <span>Level {level}</span>
            </Dropdown.Toggle>
            <Dropdown.Menu>
                <Dropdown.Header className="d-flex justify-content-between"><span>Sensitivity</span><span className="level">{level} of {SENSITIVITIES.length}</span></Dropdown.Header>
                <SensitivityRange value={level} onInput={setLevel} onChange={onChange} />
            </Dropdown.Menu>
        </Dropdown>
    );
}

/**
 * The controls that act on the folder being shown: what it is filtered by, how it is sorted and
 * shown, and the actions that apply to it. The filters live in the URL so they survive a reload.
 */
export default function LibraryToolbar({ library }) {
    const dispatch = useDispatch();
    const location = useLocation();
    const views = useSelector((state) => state.ui.view);
    const sorts = useSelector((state) => state.search.sort);
    const sensitivity = useSelector(selectSimilarSensitivity);
    const readOnly = useSelector((state) => state.settings?.current?.Security?.Library?.ReadOnly);
    const [searchParams, setSearchParams] = useSearchParams();

    // the sort and the view are remembered for each folder, and once for all the search results
    let path = null;
    try {
        path = decodeURI(location.pathname ?? '').match(/(.*\/)(.*)?/)?.[1] ?? null;
    } catch (error) {
        console.error('Error decoding the URI:', error);
    }
    if (searchParams.get('query')) path = "search";

    // a folder is scanned on its own, which neither the search results nor the top of the library
    // are: all of the library is scanned from the settings. It's asked for by its name as it is,
    // of every character escaped in its address, of which the key above leaves a # or a ? escaped
    let folder = null;
    if ((path !== null) && (path !== "search") && (path !== "/") && !readOnly) {
        try {
            folder = (location.pathname ?? '').split('/').map(decodeURIComponent).join('/').match(/(.*\/)(.*)?/)?.[1] ?? null;
        } catch (error) {
            console.error('Error decoding the URI:', error);
        }
    }

    const view = views[path] ?? views.default;
    const sort = sorts[path] ?? sorts;
    const recursive = searchParams.get("recursive") === "true";
    const duplicates = searchParams.get("duplicates") === "true";
    const similar = searchParams.get("similar") === "true";
    const favorite = getFlag(parseInt(searchParams.get("flags") ?? 0), parseInt(searchParams.get("values") ?? 0), 1) ?? false;

    // the duplicates and the similar files are one or the other
    const exclusive = { duplicates: "similar", similar: "duplicates" };

    function toggle(name, value) {
        setSearchParams((params) => {
            if (value) {
                params.set(name, true);
                if (exclusive[name]) params.delete(exclusive[name]);
            } else {
                params.delete(name);
            }
            // the one file whose look-alikes are listed only goes with those that look alike
            if (params.get("similar") !== "true") params.delete("like");
            return params;
        });
    }

    function toggleFavorite() {
        setSearchParams((params) => {
            const [flags, values] = setFlag(params.get("flags") ?? 0, params.get("values") ?? 0, 1, !favorite);
            if (flags) {
                params.set("flags", flags);
            } else {
                params.delete("flags");
            }
            if (values) {
                params.set("values", values);
            } else {
                params.delete("values");
            }
            return params;
        });
    }

    /**
     * Queue a scan or an update of the folder being shown, which starts a moment later and tells
     * how far it is among the activity.
     */
    async function scan(action) {
        const label = scans.find((item) => item.key === action)?.label;
        if (!folder || !label) return;
        try {
            const response = await fetch(`/api/settings/scanner/${action}?path=${encodeURIComponent(folder)}`, {
                method: "POST",
                headers: {
                    accept: "application/json",
                },
            });
            if (!response.ok) {
                const error = await response.json().catch(() => ({}));
                throw new Error(error.message ?? error.detail ?? error.title ?? response.statusText);
            }
            toast.info(`${label} of "${folder.split("/").filter(Boolean).pop()}" queued.`);
        } catch (error) {
            toast.error(error.message);
        }
    }

    return (
        <div className="library-toolbar toolbar">
            <div className="chips">
                <Chip icon={favorite ? "bi-star-fill" : "bi-star"} label="Favorites" title="Only show the favorites" active={favorite} onClick={toggleFavorite} />
                <Chip icon="bi-files" label="Duplicates" title="Only show the files that have duplicates" active={duplicates} onClick={() => toggle("duplicates", !duplicates)} />
                <Chip icon="bi-images" label="Similar" title="Only show the photos and the videos that look like another one, whatever their size or format" active={similar && !duplicates} onClick={() => toggle("similar", !similar)} />
                {
                    // how alike the files have to look, which only matters while they're listed
                    (similar && !duplicates) ?
                    <SensitivityDropdown value={sensitivity} onChange={(level) => dispatch(setSimilarSensitivity(level))} />
                    : <></>
                }
                <Chip icon="bi-diagram-3" label="Subfolders" title="Include everything in the subfolders" active={recursive} onClick={() => toggle("recursive", !recursive)} />
            </div>
            <span className="divider" />
            <FilterDropdown searchParams={searchParams} setSearchParams={setSearchParams} />
            <SortDropdown name="sort" tooltip="Sort" label="Sort" value={sort} overridden={path in sorts} onChange={(value) => dispatch(setSort({ path, ...value }))} onReset={() => dispatch(resetSort({ path }))} />
            <ViewDropdown name="view" tooltip="View" value={view} overridden={path in views} onChange={(value) => dispatch(setView({ path, value }))} onReset={() => dispatch(resetView({ path }))} />
            <Dropdown className="selection-menu d-inline" align="end" onSelect={(key) => library.current?.onSelect(selections.find((selection) => selection.key === key)?.predicate)}>
                <Dropdown.Toggle id="dropdown-selection" className="border-0 shadow-none" variant="outline-secondary" title="Select">
                    <i className="icon bi bi-check2-circle"></i>
                </Dropdown.Toggle>
                <Dropdown.Menu>
                    <Dropdown.Header>Select</Dropdown.Header>
                {
                    // among the files that look alike it's all but the one to keep of each group
                    selections.map((selection) => ((selection.key === "duplicates") && similar && !duplicates) ? { ...selection, label: "Similar", icon: "bi-images" } : selection).map((selection) => (
                        <Dropdown.Item key={selection.key} eventKey={selection.key} active={false}>
                            <span className="d-flex align-items-center"><i className={cx("bi pe-3", selection.icon)}></i>{selection.label}</span>
                        </Dropdown.Item>
                    ))
                }
                </Dropdown.Menu>
            </Dropdown>
            {
                folder ?
                <Dropdown className="scanner-menu d-inline" align="end" onSelect={scan}>
                    <Dropdown.Toggle id="dropdown-scanner" className="border-0 shadow-none" variant="outline-secondary" title="Scan This Folder">
                        <i className="icon bi bi-arrow-clockwise"></i>
                    </Dropdown.Toggle>
                    <Dropdown.Menu>
                        <Dropdown.Header>This Folder</Dropdown.Header>
                    {
                        scans.map((item) => (
                            <Dropdown.Item key={item.key} eventKey={item.key} active={false} title={item.title}>
                                <span className="d-flex align-items-center"><i className={cx("bi pe-3", item.icon)}></i>{item.label}</span>
                            </Dropdown.Item>
                        ))
                    }
                    </Dropdown.Menu>
                </Dropdown>
                : <></>
            }
            <Button name="new-folder" icon="bi-folder-plus" tooltip="New Folder" onClick={() => library.current?.createFolder()} />
        </div>
    );
}
