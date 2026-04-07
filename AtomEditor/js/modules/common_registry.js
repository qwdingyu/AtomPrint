/**
 * AtomPrint Control Registry (v2.0)
 * 中央控件定义表：管理所有排版控件的【创建逻辑】与【属性映射】
 */

export const ControlRegistry = {
    // 通用属性定义，减少重复代码
    commonSchema: [
        { key: 'left', label: 'X (mm)', type: 'number', category: 'Geometry' },
        { key: 'top', label: 'Y (mm)', type: 'number' },
        { key: 'width', label: 'Width (mm)', type: 'number', condition: (o) => !o.lockScalingX },
        { key: 'height', label: 'Height (mm)', type: 'number', condition: (o) => !o.lockScalingY },
        { key: 'angle', label: 'Rotation (°)', type: 'number' },
        { key: 'lockMovementX', label: 'Lock (锁定)', type: 'checkbox', category: 'Guard' },
        
        // --- VDP (Variable Data Printing) Schema ---
        { key: 'sourceMode', label: 'Data Source', type: 'select', options: ['fixed', 'variable', 'counter', 'datetime'], category: 'Data Binding' },
        { key: 'variableName', label: 'Variable Name', type: 'text', category: 'Data Binding', condition: (o) => o.sourceMode === 'variable' },
        { key: 'counterStart', label: 'Start Value', type: 'number', category: 'Data Binding', condition: (o) => o.sourceMode === 'counter' },
        { key: 'counterStep', label: 'Increment', type: 'number', category: 'Data Binding', condition: (o) => o.sourceMode === 'counter' },
        { key: 'counterPadding', label: 'Padding (0s)', type: 'number', category: 'Data Binding', condition: (o) => o.sourceMode === 'counter' },
        { key: 'dataPrefix', label: 'Prefix', type: 'text', category: 'Data Binding', condition: (o) => o.sourceMode && o.sourceMode !== 'fixed' },
        { key: 'dataSuffix', label: 'Suffix', type: 'text', category: 'Data Binding', condition: (o) => o.sourceMode && o.sourceMode !== 'fixed' }
    ],

    controls: {
        'text': {
            label: 'Text',
            create: (fabric, props) => new fabric.Textbox('New Text', { ...props, strokeWidth: 0 }),
            schema: [
                { key: 'text', label: 'Content', type: 'text', category: 'Typography' },
                { key: 'fontSize', label: 'Size (pt)', type: 'number' },
                { key: 'fontFamily', label: 'Font', type: 'font' },
                { key: 'fontWeight', label: 'Bold', type: 'checkbox' },
                { key: 'inverse', label: 'Inverse (反白)', type: 'checkbox' }
            ]
        },
        'textbox': {
             label: 'Text',
             create: (fabric, props) => new fabric.Textbox('New Text', { ...props, strokeWidth: 0 }),
             schema: [
                 { key: 'text', label: 'Content', type: 'text', category: 'Typography' },
                 { key: 'fontSize', label: 'Size (pt)', type: 'number' },
                 { key: 'fontFamily', label: 'Font', type: 'font' },
                 { key: 'fontWeight', label: 'Bold', type: 'checkbox' },
                 { key: 'inverse', label: 'Inverse (反白)', type: 'checkbox' }
             ]
         },
        'rect': {
            label: 'Rectangle',
            create: (fabric, props) => new fabric.Rect({ ...props, fill: 'transparent', stroke: 'black', strokeWidth: 1.5 }),
            schema: [
                { key: 'strokeWidth', label: 'Line Weight', type: 'number', category: 'Style' },
                { key: 'inverse', label: 'Inverse (反白)', type: 'checkbox' }
            ]
        },
        'line': {
            label: 'Line',
            create: (fabric, props) => {
                const w = props.width || 100;
                const line = new fabric.Line([0, 0, w, 0], { 
                    ...props, 
                    stroke: 'black',
                    strokeWidth: 2,
                    originX: 'center',
                    originY: 'center'
                });
                line.setControlsVisibility({ mt: false, mb: false });
                return line;
            },
            schema: [
                { key: 'strokeWidth', label: 'Thickness', type: 'number' }
            ]
        },
        'barcode': {
            label: '1D Barcode',
            isComplex: true,
            create: (fabric, props) => {
                const w = props.width;
                const h = props.height;
                const placeholder = new fabric.Rect({ width: w, height: h, fill: 'transparent', strokeWidth: 0, originX: 'center', originY: 'center', selectable: false });
                const dummyImg = new fabric.Rect({ width: w, height: h, fill: '#eee', originX: 'center', originY: 'center', selectable: false });
                const text = new fabric.Text('12345678', { fontSize: 10, originX: 'center', originY: 'top', left: 0, visible: false, selectable: false });
                
                // Fixed Group Structure: [0]=Placeholder, [1]=Content(Img/Rect), [2]=Text
                const group = new fabric.Group([placeholder, dummyImg, text], { 
                    ...props, 
                    atomType: 'barcode', 
                    barcodeData: '12345678',
                    showInterpretation: false 
                });
                return group;
            },
            schema: [
                { key: 'barcodeData', label: 'Code Data', type: 'text', category: 'Data' },
                { key: 'showInterpretation', label: 'Show Text', type: 'checkbox' },
                { key: 'inverse', label: 'Inverse (反白)', type: 'checkbox' }
            ]
        },
        'table': {
            label: 'Grid Table',
            create: (fabric, props) => {
                const w = props.width || 200, h = props.height || 100, rows = 3, cols = 2, parts = [];
                parts.push(new fabric.Rect({ width: w, height: h, fill: 'transparent', stroke: 'black', strokeWidth: 1.5, originX: 'center', originY: 'center' }));
                for(let i=1; i<rows; i++) parts.push(new fabric.Line([-w/2, -h/2+(i*h/rows), w/2, -h/2+(i*h/rows)], { stroke: 'black', strokeWidth: 1 }));
                for(let i=1; i<cols; i++) parts.push(new fabric.Line([-w/2+(i*w/cols), -h/2, -w/2+(i*w/cols), h/2], { stroke: 'black', strokeWidth: 1 }));
                return new fabric.Group(parts, { ...props, originX: 'center', originY: 'center', atomType: 'table' });
            },
            schema: [
                { key: 'strokeWidth', label: 'Line Weight', type: 'number' }
            ]
        },
        'qrcode': {
            label: 'QR Code',
            isComplex: true,
            create: (fabric, props) => {
                const w = props.width, h = props.height;
                const placeholder = new fabric.Rect({ width: w, height: h, fill: 'transparent', strokeWidth: 0, originX: 'center', originY: 'center', selectable: false });
                const dummyImg = new fabric.Rect({ width: w, height: h, fill: '#eee', originX: 'center', originY: 'center', selectable: false });
                const text = new fabric.Text('', { visible: false }); 
                
                return new fabric.Group([placeholder, dummyImg, text], { 
                    ...props, 
                    lockUniScaling: true, 
                    atomType: 'qrcode', 
                    barcodeData: 'ATOMPRINT-QR-DEMO-001' 
                });
            },
            schema: [
                { key: 'barcodeData', label: 'URL/Data', type: 'text', category: 'Data' },
                { key: 'inverse', label: 'Inverse (反白)', type: 'checkbox' }
            ]
        },
        'datamatrix': {
            label: 'DataMatrix',
            isComplex: true,
            create: (fabric, props) => {
                const w = props.width, h = props.height;
                const placeholder = new fabric.Rect({ width: w, height: h, fill: 'transparent', strokeWidth: 0, originX: 'center', originY: 'center', selectable: false });
                const dummyImg = new fabric.Rect({ width: w, height: h, fill: '#eee', originX: 'center', originY: 'center', selectable: false });
                const text = new fabric.Text('', { visible: false });

                return new fabric.Group([placeholder, dummyImg, text], { 
                    ...props, 
                    lockUniScaling: true, 
                    atomType: 'datamatrix', 
                    barcodeData: 'DM-DATA-001' 
                });
            },
            schema: [
                { key: 'barcodeData', label: 'Data', type: 'text', category: 'Data' },
                { key: 'inverse', label: 'Inverse (反白)', type: 'checkbox' }
            ]
        },
        'circle': {
            label: 'Circle',
            create: (fabric, props) => {
                // Use explicit radius if provided, otherwise derive from width
                const radius = props.radius || ((props.width || 100) / 2);
                return new fabric.Circle({ ...props, radius: radius, fill: 'transparent', stroke: 'black', strokeWidth: 1.5 });
            },
            schema: [
                { key: 'radius', label: 'Radius (mm)', type: 'number' },
                { key: 'strokeWidth', label: 'Line Weight', type: 'number' }
            ]
        },
        'image': {
            label: 'Image',
            isAsync: true,
            create: (fabric, props) => {
                return new Promise(resolve => {
                    const input = document.createElement('input');
                    input.type = 'file'; input.accept = 'image/*';
                    input.onchange = (e) => {
                        const file = e.target.files[0];
                        const reader = new FileReader();
                        reader.onload = (f) => {
                            fabric.Image.fromURL(f.target.result, (img) => {
                                img.set({ ...props, strokeWidth: 0, scaleX: 0.5, scaleY: 0.5 });
                                resolve(img);
                            });
                        };
                        reader.readAsDataURL(file);
                    };
                    input.click();
                });
            },
            schema: [
                { key: 'opacity', label: 'Opacity', type: 'number' }
            ]
        }
    }
};
