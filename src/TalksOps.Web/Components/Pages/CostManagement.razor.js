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
    const definitions = Array.from(categories, ([name, color]) =>
        ({ name, key: name, color, data: [] }));
    const definitionByName = new Map(definitions.map(definition => [definition.name, definition]));
    const barsByDate = new Map();
    const duplicateNames = new Map();
    for (const event of data.events) {
        const timestamp = parseDate(event.startDate);
        const layout = barsByDate.get(timestamp) ?? { eventCount: 0, nextSlot: 0 };
        layout.eventCount++;
        barsByDate.set(timestamp, layout);
        const duplicateKey = JSON.stringify([timestamp, event.eventName]);
        duplicateNames.set(duplicateKey, (duplicateNames.get(duplicateKey) ?? 0) + 1);
    }

    const seenNames = new Map();
    const allValues = [];
    for (const event of data.events) {
        const timestamp = parseDate(event.startDate);
        const layout = barsByDate.get(timestamp);
        const duplicateKey = JSON.stringify([timestamp, event.eventName]);
        const duplicateIndex = (seenNames.get(duplicateKey) ?? 0) + 1;
        seenNames.set(duplicateKey, duplicateIndex);
        const duplicateCount = duplicateNames.get(duplicateKey);
        const eventLabel = duplicateCount > 1
            ? `${event.eventName} (${duplicateIndex} of ${duplicateCount})`
            : event.eventName;
        let stackBottom = 0;
        for (const cost of event.costs) {
            const stackTop = stackBottom + cost.value;
            const definition = definitionByName.get(cost.category);
            definition.data.push({
                value: [timestamp, stackTop],
                eventId: event.eventId,
                slot: layout.nextSlot,
                eventCount: layout.eventCount,
                stackBottom,
                stackTop,
                color: cost.color,
                tooltipText: `${eventLabel}\n${event.dateDisplay}\nCategory: ${cost.category} — ${cost.display}\nTotal: ${event.totalDisplay}`
            });
            stackBottom = stackTop;
        }
        allValues.push(stackBottom);
        layout.nextSlot++;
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
    const centerX = api.coord([timestamp, 0])[0];
    const bottomY = api.coord([timestamp, item.stackBottom])[1];
    const topY = api.coord([timestamp, item.stackTop])[1];
    const barWidth = 12;
    const slotStep = 14;
    const groupWidth = (item.eventCount - 1) * slotStep + barWidth;
    const centeredGroupLeft = centerX - groupWidth / 2;
    const chartLeft = parameters.coordSys.x;
    const chartRight = chartLeft + parameters.coordSys.width;
    const groupLeft = Math.max(chartLeft, Math.min(centeredGroupLeft, chartRight - groupWidth));
    const x = groupLeft + item.slot * slotStep;
    const isZero = item.stackBottom === item.stackTop;
    const rectangle = {
        x,
        y: isZero ? bottomY - 2 : Math.min(bottomY, topY),
        width: barWidth,
        height: isZero ? 4 : Math.max(1, Math.abs(bottomY - topY))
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
