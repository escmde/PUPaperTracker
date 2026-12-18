(function () {
    var databaseName = 'PUPaperTrackerReviewTransfer';
    var storeName = 'files';
    var maxAge = 6 * 60 * 60 * 1000;

    function openDatabase() {
        return new Promise(function (resolve, reject) {
            if (!window.indexedDB) {
                reject(new Error('Browser storage is unavailable.'));
                return;
            }

            var request = window.indexedDB.open(databaseName, 1);
            request.onupgradeneeded = function () {
                if (!request.result.objectStoreNames.contains(storeName)) {
                    request.result.createObjectStore(storeName, { keyPath: 'studentId' });
                }
            };
            request.onsuccess = function () { resolve(request.result); };
            request.onerror = function () { reject(request.error || new Error('Browser storage could not be opened.')); };
            request.onblocked = function () { reject(new Error('Browser storage is busy.')); };
        });
    }

    function load(studentId) {
        return openDatabase().then(function (database) {
            return new Promise(function (resolve, reject) {
                var transaction = database.transaction(storeName, 'readonly');
                var request = transaction.objectStore(storeName).get(String(studentId));
                var record;
                request.onsuccess = function () { record = request.result || null; };
                request.onerror = function () { reject(request.error || new Error('The carried file could not be read.')); };
                transaction.oncomplete = function () {
                    database.close();
                    if (record && Date.now() - record.savedAt > maxAge) {
                        remove(studentId).then(function () { resolve(null); }, reject);
                    } else {
                        resolve(record);
                    }
                };
                transaction.onerror = function () { database.close(); reject(transaction.error || new Error('The carried file could not be read.')); };
                transaction.onabort = function () { database.close(); reject(transaction.error || new Error('The carried file could not be read.')); };
            });
        });
    }

    function save(studentId, file, metadata) {
        return load(studentId).catch(function () { return null; }).then(function (previous) {
            var record = {
                studentId: String(studentId),
                file: file,
                metadata: metadata === undefined ? (previous && previous.metadata) || null : metadata,
                checkedHash: previous && previous.checkedHash || null,
                checkedTitle: previous && previous.checkedTitle || '',
                checkedAbstract: previous && previous.checkedAbstract || '',
                checkedAt: previous && previous.checkedAt || null,
                savedAt: Date.now()
            };
            return write(record);
        });
    }

    function write(record) {
        return openDatabase().then(function (database) {
            return new Promise(function (resolve, reject) {
                var transaction = database.transaction(storeName, 'readwrite');
                transaction.objectStore(storeName).put(record);
                transaction.oncomplete = function () { database.close(); resolve(record); };
                transaction.onerror = function () { database.close(); reject(transaction.error || new Error('The file could not be carried over.')); };
                transaction.onabort = function () { database.close(); reject(transaction.error || new Error('The file could not be carried over.')); };
            });
        });
    }

    function fingerprint(file) {
        if (!window.crypto || !window.crypto.subtle || !file || !file.arrayBuffer) {
            return Promise.reject(new Error('Secure file verification is unavailable.'));
        }
        return file.arrayBuffer().then(function (buffer) {
            return window.crypto.subtle.digest('SHA-256', buffer);
        }).then(function (digest) {
            return Array.from(new Uint8Array(digest)).map(function (byte) {
                return byte.toString(16).padStart(2, '0');
            }).join('');
        });
    }

    function markChecked(studentId, file, context, metadata) {
        return fingerprint(file).then(function (hash) {
            return load(studentId).catch(function () { return null; }).then(function (previous) {
                return write({
                    studentId: String(studentId),
                    file: file,
                    metadata: metadata === undefined ? previous && previous.metadata || null : metadata,
                    checkedHash: hash,
                    checkedTitle: String(context && context.title || ''),
                    checkedAbstract: String(context && context.abstract || ''),
                    checkedAt: Date.now(),
                    savedAt: Date.now()
                });
            });
        });
    }

    function inspect(studentId, file, context) {
        return Promise.all([load(studentId), fingerprint(file)]).then(function (values) {
            var record = values[0];
            var sameFile = !!record && !!record.checkedHash && record.checkedHash === values[1];
            var sameDetails = sameFile
                && record.checkedTitle === String(context && context.title || '')
                && record.checkedAbstract === String(context && context.abstract || '');
            return {
                checked: !!sameDetails,
                previouslyChecked: !!record && !!record.checkedHash,
                sameFile: !!sameFile
            };
        });
    }

    function isChecked(studentId, file, context) {
        return inspect(studentId, file, context).then(function (state) { return state.checked; });
    }

    function remove(studentId) {
        return openDatabase().then(function (database) {
            return new Promise(function (resolve, reject) {
                var transaction = database.transaction(storeName, 'readwrite');
                transaction.objectStore(storeName).delete(String(studentId));
                transaction.oncomplete = function () { database.close(); resolve(); };
                transaction.onerror = function () { database.close(); reject(transaction.error || new Error('The carried file could not be cleared.')); };
                transaction.onabort = function () { database.close(); reject(transaction.error || new Error('The carried file could not be cleared.')); };
            });
        });
    }

    window.pupReviewFileTransfer = {
        load: load,
        get: function (studentId) { return load(studentId).then(function (record) { return record && record.file || null; }); },
        save: save,
        markChecked: markChecked,
        isChecked: isChecked,
        inspect: inspect,
        fingerprint: fingerprint,
        remove: remove
    };
})();
