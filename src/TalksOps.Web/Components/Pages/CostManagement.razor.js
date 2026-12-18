const charts = new WeakMap();
const resizeObservers = new WeakMap();
const activeHosts = new Set();
let echartsModule;

export async function renderCostChart(host, data) {
    disposeCostChart(host);
    if (!host.isConnected || host.dataset.year !== String(data.year)) {
        return;
    }

    try {
        echartsModule ??= await import("../../lib/echarts/echarts-5.6.0.min.mjs");
        if (!host.isConnected || host.dataset.year !== String(data.year)) {
            return;
        }

        const chart = echartsModule.init(host, null, { renderer: "svg" });
        charts.set(host, chart);
        activeHosts.add(host);
        const chartData = prepareChartData(data);
        chart.setOption({
            useUTC: true,
            animation: false,
            grid: { left: 56, right: 20, top: 24, bottom: 82 },
            tooltip: {
                trigger: "item",
                confine: true,
                renderMode: "richText",
                formatter: parameters => Array.isArray(parameters)
                    ? parameters[0]?.data?.tooltipText ?? ""
                    : parameters.data?.tooltipText ?? ""
            },
            xAxis: {
                type: "time",
                min: chartData.yearStart,
                max: chartData.yearEnd,
                axisLabel: {
                    hideOverlap: true,
                    formatter: value => new Intl.DateTimeFormat("en-US", {
                        month: "short",
                        day: "numeric",
                        timeZone: "UTC"
                    }).format(new Date(Number(value)))
                },
                splitLine: { show: false }
            },
            yAxis: {
                type: "value",
                min: 0,
                max: chartData.yMax,
                axisLabel: {
                    formatter: value => Number(value).toFixed(2)
                },
                splitLine: { lineStyle: { color: "#e5e7eb" } }
            },
            dataZoom: [
                { type: "inside", xAxisIndex: 0, filterMode: "none" },
                { type: "slider", xAxisIndex: 0, filterMode: "none", height: 16, bottom: 12 }
            ],
            series: chartData.series.map(series => ({
                name: series.name,
                type: "custom",
                coordinateSystem: "cartesian2d",
                encode: { x: 0, y: 1 },
                data: series.data,
                renderItem: (parameters, api) =>
                    renderBar(parameters, api, chartData, series.data[parameters.dataIndex])
            }))
        }, true);

        const observer = new ResizeObserver(() => chart.resize());
        observer.observe(host);
        resizeObservers.set(host, observer);
    } catch (error) {
        disposeCostChart(host);
        throw error;
    }
}

export function disposeCostChart(host) {
    resizeObservers.get(host)?.disconnect();
    resizeObservers.delete(host);
    charts.get(host)?.dispose();
    charts.delete(host);
    activeHosts.delete(host);
}

export function disposeAllCostCharts() {
    for (const host of activeHosts) {
        disposeCostChart(host);
    }
}

function prepareChartData(data) {
    const categories = data.events.flatMap(event => event.costs)
        .reduce((unique, cost) => {
            if (!unique.has(cost.category)) {
                unique.set(cost.category, cost.color);
            }
            return unique;
        }, new Map());
    const definitions = [
        { name: "Total", key: null, color: "#000000", data: [] },
        ...Array.from(categories, ([name, color]) => ({ name, key: name, color, data: [] }))
    ];
    const definitionByName = new Map(definitions.map(definition => [definition.key, definition]));
    const barsByDate = new Map();
    const duplicateNames = new Map();
    for (const event of data.events) {
        const timestamp = parseDate(event.startDate);
        const layout = barsByDate.get(timestamp) ?? { slotCount: 0, eventCount: 0, nextSlot: 0 };
        layout.slotCount += event.costs.length + 1;
        layout.eventCount++;
        barsByDate.set(timestamp, layout);
        const duplicateKey = JSON.stringify([timestamp, event.eventName]);
        duplicateNames.set(duplicateKey, (duplicateNames.get(duplicateKey) ?? 0) + 1);
    }

    for (const layout of barsByDate.values()) {
        layout.slotCount += layout.eventCount - 1;
    }

    const seenNames = new Map();
    const allValues = [];
    for (const event of data.events) {
        const timestamp = parseDate(event.startDate);
        const layout = barsByDate.get(timestamp);
        const firstSlot = layout.nextSlot;
        const duplicateKey = JSON.stringify([timestamp, event.eventName]);
        const duplicateIndex = (seenNames.get(duplicateKey) ?? 0) + 1;
        seenNames.set(duplicateKey, duplicateIndex);
        const duplicateCount = duplicateNames.get(duplicateKey);
        const eventLabel = duplicateCount > 1
            ? `${event.eventName} (${duplicateIndex} of ${duplicateCount})`
            : event.eventName;
        const eventBars = [
            { key: null, name: "Total", value: event.total, display: event.totalDisplay, color: "#000000" },
            ...event.costs.map(cost => ({
                key: cost.category,
                name: cost.category,
                value: cost.value,
                display: cost.display,
                color: cost.color
            }))
        ];

        for (let index = 0; index < eventBars.length; index++) {
            const bar = eventBars[index];
            const definition = definitionByName.get(bar.key);
            definition.data.push({
                value: [timestamp, bar.value],
                eventId: event.eventId,
                slot: firstSlot + index,
                slotCount: layout.slotCount,
                color: bar.color,
                tooltipText: `${eventLabel}\n${event.dateDisplay}\n${bar.key === null
                    ? `Total: ${bar.display}`
                    : `Category: ${bar.name} — ${bar.display}`}`
            });
            allValues.push(bar.value);
        }

        layout.nextSlot += eventBars.length + 1;
    }

    const dateTimestamps = Array.from(barsByDate.keys()).sort((left, right) => left - right);
    const yearEnd = parseDate(`${data.year}-12-31`);
    return {
        series: definitions,
        dateTimestamps,
        yearStart: parseDate(`${data.year}-01-01`),
        yearEnd,
        yearSpan: yearEnd - parseDate(`${data.year}-01-01`) || 1,
        yMax: Math.max(...allValues) > 0 ? Math.max(...allValues) * 1.12 : 1
    };
}

function renderBar(parameters, api, chartData, item) {
    const timestamp = api.value(0);
    const value = api.value(1);
    const centerX = api.coord([timestamp, 0])[0];
    const zeroY = api.coord([timestamp, 0])[1];
    const valueY = api.coord([timestamp, value])[1];
    const dateIndex = chartData.dateTimestamps.indexOf(timestamp);
    const neighboringDistances = [];

    if (dateIndex > 0) {
        neighboringDistances.push(timestamp - chartData.dateTimestamps[dateIndex - 1]);
    }
    if (dateIndex < chartData.dateTimestamps.length - 1) {
        neighboringDistances.push(chartData.dateTimestamps[dateIndex + 1] - timestamp);
    }

    const nearestGap = neighboringDistances.length > 0
        ? Math.min(...neighboringDistances) * parameters.coordSys.width / chartData.yearSpan
        : 48;
    const slotStep = Math.min(12, nearestGap * 0.78 / item.slotCount);
    const barWidth = slotStep * 0.78;
    const centeredGroupLeft = centerX - ((item.slotCount - 1) / 2) * slotStep - barWidth / 2;
    const groupWidth = (item.slotCount - 1) * slotStep + barWidth;
    const chartLeft = parameters.coordSys.x;
    const chartRight = chartLeft + parameters.coordSys.width;
    const groupLeft = Math.max(chartLeft, Math.min(centeredGroupLeft, chartRight - groupWidth));
    const x = groupLeft + item.slot * slotStep;
    const isZero = value === 0;
    const rectangle = {
        x,
        y: isZero ? zeroY - 2 : Math.min(zeroY, valueY),
        width: barWidth,
        height: isZero ? 4 : Math.max(1, Math.abs(zeroY - valueY))
    };
    const clipped = echartsModule.graphic.clipRectByRect(rectangle, parameters.coordSys);
    if (!clipped) {
        return null;
    }

    return {
        type: "rect",
        shape: clipped,
        style: { fill: item.color }
    };
}

function parseDate(dateText) {
    const [year, month, day] = dateText.split("-").map(Number);
    const date = new Date(0);
    date.setUTCHours(0, 0, 0, 0);
    date.setUTCFullYear(year, month - 1, day);
    return date.getTime();
}
